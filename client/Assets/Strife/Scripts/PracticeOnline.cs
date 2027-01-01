using System;
using System.Collections.Generic;
using System.Linq;
using Mapbox.BaseModule.Data.Vector2d;
using Mapbox.BaseModule.Map;
using Strife.Practice;
using UnityEngine;
using UnityEngine.UI;

namespace Strife
{
    /// The same battle against real people. The server plays it; the phone shows the
    /// latest it was told, and sends along what the player does.
    public partial class PracticeRound
    {
        enum Mode { Menu, Computers, Friends }
        const string ModeKey = "battle.mode";
        static Mode Chosen { get => (Mode)PlayerPrefs.GetInt(ModeKey, 0); set => PlayerPrefs.SetInt(ModeKey, (int)value); }
        bool Online => Chosen == Mode.Friends;

        readonly Queue<Matches.Ask> toSend = new();
        Matches.View view;
        bool leaving;
        bool lobby; // the cards before a match are up
        string shown = ""; // what the waiting card says

        /// What there is to play.
        void ShowMenu()
        {
            var c = Sheet(Matches.In ? 398 : 338);
            Title(c, "Strife", 40);
            leaving = false;
            Flat.Write(c, 24, 74, -24, 46, 18, Flat.Soft, false, TextAnchor.MiddleCenter).text = "Take the neighborhood together,\nand hold the most land at the end.";
            Flat.Button(Paper.At(c, 20, 136, -20, 56), Matches.In ? "Back to your match" : "Play with friends", Flat.Main, () => Choose(Mode.Friends), 21);
            Flat.Button(Paper.At(c, 20, 204, -20, 48), "Play against computers", Flat.Plain, () => Choose(Mode.Computers));
            Flat.Button(Paper.At(c, 20, 264, -20, 48), "Open-world version", Flat.Plain, () => Open(false));
            if (!Matches.In) return;
            Flat.Push gone = null;
            gone = Flat.Button(Paper.At(c, 20, 324, -20, 48), "Leave your match for good", Flat.Plain, () =>
            {
                if (!leaving)
                {
                    (leaving, gone.Words.text) = (true, "You can't come back. Sure?");
                    return;
                }
                Matches.Leave();
                ShowMenu();
            });
        }

        static void Title(RectTransform c, string words, int size) =>
            Flat.Write(c, 20, 20, -20, 50, size, Flat.Ink, true, TextAnchor.MiddleCenter).text = words;

        void Choose(Mode mode)
        {
            Chosen = mode;
            PlayerPrefs.Save();
            menuUp = false;
            panel.gameObject.SetActive(false);
        }

        /// Back to the first card. A battle goes on without the player.
        void Away()
        {
            Keep();
            Chosen = Mode.Menu;
            Open(true);
        }

        // ---- before the match

        string FriendName { get => PlayerPrefs.GetString("match.name"); set => PlayerPrefs.SetString("match.name", value); }

        void ShowDoor()
        {
            lobby = true;
            shown = "";
            var busy = false;
            StartCoroutine(Listen()); // asks about the location now, and not in the middle of the match
            var c = Sheet(446, 70);
            Title(c, "Play with friends", 26);
            if (!Matches.Ready)
            {
                Flat.Write(c, 24, 90, -24, 80, 18, Flat.Soft, false, TextAnchor.UpperCenter).text = "This version of the app doesn't know a match server yet.";
                Flat.Button(Paper.At(c, 20, 372, -20, 48), "Back", Flat.Plain, Away);
                return;
            }
            var name = Flat.Field(Paper.At(c, 20, 80, -20, 50, "Name"), "Your name", 16);
            name.text = FriendName;
            Flat.Button(Paper.At(c, 20, 146, -20, 54), "Create a match", Flat.Main, () => _ = Enter(() => Matches.Make(name.text.Trim())), 20);
            Flat.Write(c, 22, 218, -22, 26, 17, Flat.Soft, false, TextAnchor.MiddleCenter).text = "or join a friend's";
            var code = Flat.Field(Paper.At(c, 20, 254, -20, 50, "Code"), "Their code", 5);
            Flat.Button(Paper.At(c, 20, 316, -20, 50), "Join", Flat.Plain, () => _ = Enter(() => Matches.Join(code.text.Trim(), name.text.Trim())), 20);
            Flat.Button(Paper.At(c, 20, 382, -20, 44), "Back", Flat.Plain, Away);

            async Awaitable Enter(Func<Awaitable> how)
            {
                if (busy) return;
                busy = true;
                FriendName = name.text.Trim();
                try { await how(); }
                catch (Matches.Trouble t) { if (this != null) Say(t.Message); return; }
                finally { busy = false; }
                if (this != null) _ = Talk();
            }
        }

        static readonly string[] TeamNames = { "Purples", "Reds" };
        static readonly Color32[] TeamColors = { AreaMap.Teams[3], AreaMap.Teams[0] };

        /// Everyone calls the teams by the same colors. Battles count the player's own first.
        void Sides()
        {
            var side = Online ? PlayerPrefs.GetInt("match.side", 0) : 0;
            Colors = new[] { TeamColors[side], TeamColors[1 - side] };
            Names = new[] { "your team", Online ? "the " + TeamNames[1 - side] : "the Gondoliers" };
        }

        static int Hours { get => PlayerPrefs.GetInt("match.hours", 12); set => PlayerPrefs.SetInt("match.hours", value); }

        /// Who is in, while the match has not begun. The host sorts the teams here.
        void ShowWaiting()
        {
            var says = $"{view.host} {string.Join("|", view.seats.Select(s => s.team + s.name + s.you))}";
            if (shown == says) return;
            (shown, lobby) = (says, true);
            var rows = Mathf.Max(2, Enumerable.Range(0, 2).Max(t => view.seats.Count(s => s.team == t)));
            var high = 40 * rows;
            var c = Sheet(high + (view.host ? 424 : 284));
            Flat.Write(c, 20, 18, -20, 28, 18, Flat.Soft, false, TextAnchor.MiddleCenter).text = "Friends join with this code";
            Flat.Write(c, 20, 48, -20, 60, 46, Flat.Ink, true, TextAnchor.MiddleCenter).text = view.code;
            for (var team = 0; team < 2; team++)
            {
                var side = Paper.Box("Team", c, new(team * .5f, 1), new(team * .5f + .5f, 1), new(team == 0 ? 20 : 6, -(160 + high)), new(team == 0 ? -6 : -20, -122));
                Flat.Round(Paper.At(side, 0, 0, -1, 30), TeamColors[team], 15, false, false);
                Flat.Write(side, 0, 0, -1, 30, 17, Flat.White, true, TextAnchor.MiddleCenter).text = TeamNames[team];
                var y = 36;
                for (var i = 0; i < view.seats.Length; i++)
                {
                    if (view.seats[i].team != team) continue;
                    var (who, seat, over) = (i, view.seats[i], 1 - team);
                    var at = Paper.At(side, 0, y, -1, 36, "Seat " + seat.name);
                    if (view.host) Flat.Round(at, Flat.Mist, 18);
                    var canGo = view.host && !seat.you;
                    Flat.OneLine(Flat.Write(at, canGo ? 12 : 4, 0, canGo ? -34 : -4, 36, 17, Flat.Ink, true, canGo ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter)).text = seat.you ? seat.name + " (you)" : seat.name;
                    if (view.host) Press(at, () => toSend.Enqueue(new Matches.Ask { act = "team", kind = who, team = over }));
                    if (canGo)
                    {
                        var drop = Paper.Box("Drop", at, new(1, 0), Vector2.one, new(-34, 0), Vector2.zero);
                        drop.gameObject.AddComponent<Image>().color = Color.clear;
                        Pieces.Put(drop, Pieces.Kind.Cross, 8, 11, 14);
                        Press(drop, () => toSend.Enqueue(new Matches.Ask { act = "drop", kind = who }));
                    }
                    y += 40;
                }
            }
            var down = 168f + high;
            Flat.Write(c, 16, down, -16, 24, 16, Flat.Soft, false, TextAnchor.MiddleCenter).text = view.host ? "Touch a name to switch teams" : $"{view.seats[0].name} sorts the teams and starts";
            down += 36;
            if (view.host)
            {
                Flat.Write(c, 22, down, 80, 40, 17, Flat.Soft).text = "Lasts";
                var lengths = new (int hours, Image back, Text words)[3];
                for (var i = 0; i < 3; i++)
                {
                    var hours = 3 << i;
                    var at = Paper.At(c, 82 + i * 74, down, 68, 40, $"Lasts {hours}");
                    lengths[i] = (hours, Flat.Round(at, Flat.Mist, 20), Flat.Write(at, 0, 0, 68, 40, 17, Flat.Ink, true, TextAnchor.MiddleCenter));
                    lengths[i].words.text = $"{hours} h";
                    Press(at, () =>
                    {
                        Hours = hours;
                        Mark();
                    });
                }
                void Mark() { foreach (var l in lengths) (l.back.color, l.words.color) = l.hours == Hours ? (Flat.White, Flat.Deep) : (Flat.Mist, Flat.Ink); }
                Mark();
                down += 56;
                var ready = Enumerable.Range(0, 2).All(t => view.seats.Any(s => s.team == t));
                var next = Flat.Button(Paper.At(c, 20, down, -20, 54), ready ? "Pick the starting tiles" : "Each team needs a player", Flat.Main, StartPicking, 20);
                next.Allow(ready);
                down += 68;
            }
            Flat.Button(Paper.At(c, 20, down, -20, 46), "Leave", Flat.Plain, LeaveMatch);
        }

        // ---- picking where the teams start

        bool picking; // the host has the bare map before them
        readonly int[] homes = { -1, -1 };
        int turn; // whose home is being picked
        RectTransform picker;
        Text pickTitle;
        Flat.Push begin;
        readonly (Image back, Text words, Text more)[] sides = new (Image, Text, Text)[2];

        void StartPicking()
        {
            if (Battle == null)
            {
                // The board as it is before anything is dealt.
                picking = true;
                var never = -99f;
                Prepare(new Battle.State
                {
                    tiles = shapes.Select(_ => new Battle.Tile { built = new int[0], rails = new int[0], fought = never, hit = never, changed = never }).ToArray(),
                    people = new[] { new Battle.Person { at = Array.FindIndex(shapes, s => s.city) } }, stock = new float[8],
                });
            }
            (picking, shown) = (true, "");
            panel.gameObject.SetActive(false);
            // All of it in view, and nobody on it yet.
            Pawn.gameObject.SetActive(false);
            Game.Player.position = Pawn.transform.position = root.TransformPoint(Spot(-30, -520)); // above the buttons
            (Orbit.Distance, Orbit.Heading) = (6600, 0);
            Orbit.Center();
            if (picker == null)
            {
                picker = Paper.Box("Picker", safe, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                pickTitle = Flat.Afloat(Flat.Write(picker, 20, 14, -20, 64, 24, Flat.Ink, true, TextAnchor.MiddleCenter));
                for (var i = 0; i < 2; i++)
                {
                    var team = i;
                    var at = Paper.Box(TeamNames[i], picker, new(i * .5f, 0), new(i * .5f + .5f, 0), new(i == 0 ? 20 : 6, 150), new(i == 0 ? -6 : -20, 212));
                    sides[i] = (Flat.Round(at, TeamColors[i], 22), Flat.Write(at, 0, 8, -1, 26, 18, Flat.White, true, TextAnchor.MiddleCenter), Flat.Write(at, 0, 33, -1, 20, 14, Flat.White, false, TextAnchor.MiddleCenter));
                    sides[i].words.text = TeamNames[i] + " start";
                    Press(at, () =>
                    {
                        turn = team;
                        FillPicker();
                    });
                }
                RectTransform Low(float from, float high) => Paper.Box("Button", picker, Vector2.zero, new(1, 0), new(20, from), new(-20, from + high));
                begin = Flat.Button(Low(82, 56), "Start the match", Flat.Main, () =>
                {
                    begin.Allow(false);
                    toSend.Enqueue(new Matches.Ask { act = "start", homes = homes.ToArray(), hours = Hours });
                }, 21);
                Flat.Button(Low(24, 46), "Back to the teams", Flat.Plain, () =>
                {
                    picking = false;
                    picker.gameObject.SetActive(false);
                    ShowWaiting();
                });
            }
            picker.gameObject.SetActive(true);
            FillPicker();
        }

        /// Puts a team's home on a tile.
        public void Pick(int tile)
        {
            if (tile < 0) return;
            if (Battle.Blocks[tile].Landmark) pickTitle.text = "Nobody starts on a landmark.\nThose have to be taken";
            else if (homes[1 - turn] == tile) pickTitle.text = $"The {TeamNames[1 - turn]} start there";
            else
            {
                if (homes[turn] >= 0) (Battle.Blocks[homes[turn]].Owner, Battle.Blocks[homes[turn]].Home) = (-1, -1);
                homes[turn] = tile;
                (Battle.Blocks[tile].Owner, Battle.Blocks[tile].Home, Battle.Blocks[tile].Linked) = (turn, turn, true);
                if (homes[1 - turn] < 0) turn = 1 - turn;
                FillPicker();
            }
        }

        void FillPicker()
        {
            var ready = homes.All(h => h >= 0);
            pickTitle.text = ready ? "Move a start, or begin" : $"Touch the tile where\nthe {TeamNames[turn]} start";
            for (var i = 0; i < 2; i++)
            {
                // Streets are not straight, and people walk about 80 meters a minute.
                sides[i].more.text = homes[i] < 0 ? "not picked yet" : !ready ? "picked" : $"{Mathf.Max(1, Mathf.RoundToInt(Battle.Distance(Battle.Blocks[homes[0]], Battle.Blocks[homes[1]]) * 1.3f / 80))} min walk apart";
                Color32 color = TeamColors[i];
                color.a = (byte)(i == turn ? 255 : 120);
                sides[i].back.color = color;
            }
            begin.Allow(ready);
        }

        // ---- where the player really is

        /// For tests: where the phone would say it is.
        public static Func<(double lat, double lng)?> Pretend;
        const float Settles = 2.5f; // seconds on a new tile before it counts, as locations jump about
        string trouble = "Finding you";
        float foundAt = -99, turnedAt;
        int turnedTo = -1;
        bool hears;

        /// Whether the player can act: with friends, only on the tile they really stand on.
        bool Present => !Online || Time.unscaledTime - foundAt < 4;

        /// Keeps the phone's location on. It is used here, and never sent anywhere.
        System.Collections.IEnumerator Listen()
        {
            if (hears || Application.isEditor) yield break;
            hears = true;
            while (true)
            {
                if (Input.location.status is LocationServiceStatus.Stopped or LocationServiceStatus.Failed) Input.location.Start(5, 2);
                yield return new WaitForSecondsRealtime(4);
            }
        }

        void OnDisable()
        {
            if (hears) Input.location.Stop();
            hears = false;
        }

        /// Follows the phone's own location onto the board.
        void Locate()
        {
            if (!hears && !Application.isEditor) StartCoroutine(Listen());
            (double lat, double lng)? spot = Pretend?.Invoke();
            if (Pretend == null)
            {
                if (Input.location.status == LocationServiceStatus.Running && Input.location.lastData.timestamp > 0)
                {
                    var now = Input.location.lastData;
                    if (now.horizontalAccuracy > 80) trouble = now.horizontalAccuracy > 900 ? "Turn on Precise Location\nfor Strife in Settings" : "Your location is too vague here.\nTry away from buildings";
                    else spot = (now.latitude, now.longitude);
                }
                else trouble = Input.location.status == LocationServiceStatus.Failed || !Input.location.isEnabledByUser ? "Allow your location\nfor Strife in Settings" : "Finding you";
            }
            if (spot == null) return;
            var at = Game.Map.MapboxMap.MapInformation.ConvertLatLngToPosition(new LatitudeLongitude(spot.Value.lat, spot.Value.lng));
            var tile = land.At(at);
            if (tile < 0)
            {
                // Far away, the view stays on the board.
                trouble = "You're outside the map.\nWalk in to play";
                return;
            }
            at.y = Game.Player.position.y;
            Game.Player.position = at;
            var me = Battle.Commanders[Me];
            if (tile == me.At)
            {
                (foundAt, turnedTo) = (Time.unscaledTime, -1);
                return;
            }
            if (Battle.Walled(Battle.Blocks[tile], Me))
            {
                trouble = "Walls. Only a mortar\nbreaks them";
                return;
            }
            if (turnedTo != tile) (turnedTo, turnedAt) = (tile, Time.unscaledTime);
            if (Present && Time.unscaledTime - turnedAt < Settles) return;
            if (Reading || placing >= 0) Close(); // what was open is about the tile before
            Battle.Enter(Me, tile);
            foundAt = Time.unscaledTime;
        }

        /// Said once, before the player sets off.
        void ShowSettingOff()
        {
            var home = Battle.Blocks.First(b => b.Home == Me);
            var c = Sheet(262);
            Flat.Write(c, 16, 20, -16, 34, 25, Flat.Ink, true, TextAnchor.MiddleCenter).text = $"You're with the {TeamNames[view.side]}";
            Flat.Write(c, 20, 66, -20, 96, 18, Flat.Soft, false, TextAnchor.MiddleCenter).text = $"{Mathf.FloorToInt(home.Troops)} troops wait at your home.\nWalk there to pick some up, and\nhold the most land when time is up.";
            Flat.Button(Paper.At(c, 20, 182, -20, 56), "See the map", Flat.Main, () =>
            {
                PlayerPrefs.SetInt("match.met", 1);
                Play();
                (Orbit.Distance, Orbit.Heading) = (5000, 0);
            }, 21);
        }

        async void LeaveMatch()
        {
            // The others see the place become free. If that fails, the host can still do it.
            try { await Matches.Tell(new Matches.Ask { act = "drop", kind = -1 }); }
            catch (Matches.Trouble) { }
            if (this == null) return;
            Matches.Leave();
            Away();
        }

        // ---- during it

        bool talking;
        Matches.Ask passing; // on its way
        float calm; // until when taps are collected, to pass them on together

        /// Asks how things stand every few seconds, and passes on what the player did.
        async Awaitable Talk()
        {
            if (talking) return;
            talking = true;
            var fails = 0;
            try
            {
                while (this != null)
                {
                    var wait = 2f;
                    try
                    {
                        var ask = new Matches.Ask { since = PlayerPrefs.GetInt("match.heard") };
                        var act = toSend.Count > 0 ? toSend.Peek() : null;
                        if (view?.started == true)
                        {
                            // The server walks along tile by tile, so that it can see nobody jumps.
                            // Whatever was done on a tile is passed on before walking off it. The
                            // server knows how far someone can have come since the last time.
                            ask.at = act != null && act.at >= 0 ? act.at : Battle != null ? Battle.Commanders[Me].At : view.state.people[0].at;
                        }
                        if (act != null) (ask.act, ask.troops, ask.tile, ask.kind, ask.team, ask.hours, ask.homes) = (act.act, act.troops, act.tile, act.kind, act.team, act.hours, act.homes);
                        passing = act;
                        var (ok, now) = await Matches.Tell(ask);
                        passing = null;
                        if (this == null) return;
                        fails = 0;
                        if (act != null)
                        {
                            toSend.Dequeue();
                            // Somebody else may just have beaten the last of them.
                            if (act.act == "attack") calm = Time.unscaledTime + .4f;
                            else if (!ok) Say("That didn't work out. Try again");
                        }
                        Show(now);
                        // Face to face, every moment counts.
                        if (Battle != null && Battle.Commanders.Any(c => c.Team != Me && c.At == Battle.Commanders[Me].At && c.Army > 0)) wait = Mathf.Min(wait, .5f);
                    }
                    catch (Matches.Trouble t)
                    {
                        if (this == null) return;
                        if (t.Status == 401)
                        {
                            Matches.Leave();
                            Away();
                            return;
                        }
                        passing = null;
                        if (++fails == 2) Say(t.Message);
                        wait = Mathf.Min(2 * fails, 10);
                    }
                    for (var until = Time.unscaledTime + wait; Time.unscaledTime < until && (toSend.Count == 0 || fails > 0 || Time.unscaledTime < calm);) await Awaitable.NextFrameAsync(destroyCancellationToken);
                }
            }
            catch (OperationCanceledException) { } // the scene closed
            finally { talking = false; }
        }

        void Show(Matches.View now)
        {
            view = now;
            if (!now.started)
            {
                if (!picking) ShowWaiting();
                else if (toSend.Count == 0) FillPicker(); // the start was refused, perhaps
                return;
            }
            if (picking || Battle == null && !Colors[Me].Equals(TeamColors[now.side]))
            {
                // Comes back in the team's own color, and on the board as it was dealt.
                picking = false;
                PlayerPrefs.SetInt("match.side", now.side);
                PlayerPrefs.Save();
                Game.Reload();
                return;
            }
            if (Battle == null)
            {
                Prepare(now.state);
                lobby = false;
                if (PlayerPrefs.GetInt("match.met", 0) == 0) ShowSettingOff();
                else Play();
            }
            else
            {
                var at = Battle.Commanders[Me].At;
                Battle.Load(now.state);
                Battle.Commanders[Me].At = at;
                // What the server has yet to hear of still shows.
                foreach (var a in toSend)
                {
                    if (a.at != at) continue;
                    if (a.act == "attack") Battle.Attack(Me, a.troops);
                    else if (a.act == "take") Battle.Take(Me);
                    else if (a.act == "move") Battle.Move(Me, a.troops, a.tile);
                }
            }
            // What happened before the app was opened is only summed up.
            var first = !heard && PlayerPrefs.GetInt("match.heard") > 0;
            heard = true;
            if (first) (away, gained, lost) = (true, 0, 0);
            foreach (var n in now.news) Tell((Battle.News)n.kind, Battle.Blocks[n.tile], n.by, n.was);
            if (now.news.Length > 0) PlayerPrefs.SetInt("match.heard", now.news.Max(n => n.id));
            if (!first) return;
            away = false;
            if (gained + lost > 0) Say($"While you were away: {gained} taken, {lost} lost");
        }

        bool heard;

        /// Passes on something the player did, which the phone already shows.
        void Pass(string act, int troops = 0, int tile = 0, int kind = 0)
        {
            if (!Online) return;
            var (at, last) = (Battle.Commanders[Me].At, toSend.LastOrDefault());
            if (act == "attack" && last != null && last != passing && last.act == act && last.at == at) last.troops += troops;
            else toSend.Enqueue(new Matches.Ask { act = act, at = at, troops = troops, tile = tile, kind = kind });
        }

        /// Who plays on a team, if they are people.
        string People(int team) => !Online ? "" : string.Join(", ", Battle.Commanders.Where(c => c.Team == team && !string.IsNullOrEmpty(c.Name)).Select(c => c.Name));
    }
}
