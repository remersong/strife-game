using System;
using System.Collections.Generic;
using System.Linq;
using Strife.Practice;
using Strife.World;
using UnityEngine;
using UnityEngine.UI;

namespace Strife
{
    /// The practice battle's interface: a map with three buttons on it. Troops,
    /// the one thing to do on this tile, and the whole board. Everything else
    /// waits in a sheet until it is asked for.
    public partial class PracticeRound
    {
        enum Menu { None, Tile, Troops, Build }

        static readonly string[] GoodsNames = { "wood", "stone", "iron", "electricity" };
        static readonly string[] KindNames = { "House", "Walls", "Mortar", "Mill", "Rail" };

        /// A tile on the rail whose troops can be moved.
        class Stop { public RectTransform at; public Image face, badge; public Text name, count; public int tile; }
        /// One of the things that can be built.
        class Choice { public Image back, picture; public Text name; }

        RectTransform safe, panel, card, shade, troopSheet, buildSheet, buttons, note, place, info, strip, fades;
        // always there
        Text clock, said;
        readonly Text[] stock = new Text[4];
        Image leadFlag, leadBack;
        Flat.Toy troops, main, map;
        Text nowhere; // why nothing can be done here
        Text gain; // how many could come along from here
        float struck = -9; // when the player last sent troops in
        // about a tile: what it makes on one side, the troops on it on the other
        Text tileName, tileState, makes, makesMore, troopsMore;
        Image goods;
        RectTransform troopsSay;
        Flat.Squad guards;
        // building
        readonly Choice[] choices = new Choice[5];
        int picked;
        Text pickedWords;
        readonly Image[] priceDots = new Image[3];
        readonly Text[] prices = new Text[3];
        Flat.Push buildIt;
        // moving troops
        Text hereCount, withCount, stays;
        RectTransform amounts; // the part below the stops
        readonly Stop[] stops = new Stop[4]; // this tile, and others on its rail
        int source; // whose troops are being moved
        Slider split;
        Flat.Push troopAct;
        // laying a rail
        Text placeWords;
        Flat.Push layRail;
        // a fight
        RectTransform fight;
        Flat.Squad mine, theirs;

        Stick stick;
        Menu menu;
        float saidAt = -99, warnedAt = -99, freshAt;
        bool ended;

        /// Whether a menu covers the map.
        bool Reading => menu is Menu.Troops or Menu.Build;

        void Interface()
        {
            fades = Paper.Box("Fades", Canvas, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            Flat.Fade(Paper.Box("Top", fades, new(0, 1), Vector2.one, new(0, -150), Vector2.zero), true, .62f);
            Flat.Fade(Paper.Box("Bottom", fades, Vector2.zero, new(1, 0), Vector2.zero, new(0, 330)), false, .84f);
            stick = Stick.Anywhere(Paper.Box("Thumb", Canvas, Vector2.zero, new(1, .7f), new(0, 200), Vector2.zero), Tap);
            safe = Paper.Box("Safe area", Canvas, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            Top();
            Bottom();

            fight = Paper.Box("Fight", safe, new(.5f, .5f), new(.5f, .5f), new(-140, 20), new(140, 80));
            mine = Flat.Troops(fight, 0, 0, 58);
            theirs = Flat.Troops(fight, 164, 0, 58);
            fight.gameObject.SetActive(false);

            note = Paper.Box("Note", safe, new(.5f, 1), new(.5f, 1), new(-160, -96), new(160, -56));
            Flat.Round(note, new(18, 58, 70, 222), 20, false, false);
            said = Paper.Box("Words", note, Vector2.zero, Vector2.one, new(16, 2), new(-16, -2)).gameObject.AddComponent<Text>();
            (said.font, said.fontSize, said.alignment, said.color, said.raycastTarget) = (Flat.Bold, 17, TextAnchor.MiddleCenter, Flat.Ink, false);
            note.gameObject.AddComponent<CanvasGroup>().blocksRaycasts = false;
            note.gameObject.SetActive(false);

            // Behind the sheets. Touching it closes them.
            shade = Paper.Box("Shade", Canvas, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            shade.gameObject.AddComponent<Image>().color = new Color32(18, 58, 70, 205);
            Press(shade, Close);
            shade.gameObject.SetActive(false);
            TroopSheet();
            BuildSheet();

            panel = Paper.Box("Panel", Canvas, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            panel.gameObject.AddComponent<Image>().color = new Color32(18, 58, 70, 228);
            panel.gameObject.SetActive(false);
        }

        void Top()
        {
            // Who is ahead, and for how much longer that can change.
            var left = Paper.At(safe, 12, 6, 112, 38, "Clock");
            left.gameObject.AddComponent<Image>().color = Color.clear;
            leadBack = Flat.Round(Paper.At(left, 2, 6, 26, 26), Flat.Mist, 13, false, false);
            leadFlag = Pieces.Put(left, Pieces.Kind.Flag, 6, 10, 18);
            clock = Flat.Afloat(Flat.Write(left, 34, 0, -2, 38, 18, Flat.Ink, true));
            clock.horizontalOverflow = HorizontalWrapMode.Overflow;
            Press(left, ShowPause);

            strip = Paper.Box("Resources", safe, Vector2.one, Vector2.one, new(-258, -44), new(-8, -6));
            for (var i = 0; i < 4; i++)
            {
                Flat.Shade(Pieces.Put(strip, Pieces.Goods(i), i * 63, 6, 26));
                stock[i] = Flat.Afloat(Flat.OneLine(Flat.Write(strip, 29 + i * 63, 0, 33, 38, 18, Flat.Ink, true)));
            }
        }

        void Bottom()
        {
            buttons = Paper.Box("Buttons", safe, Vector2.zero, new(1, 0), Vector2.zero, new(0, 190));
            RectTransform Spot(string name, float anchor, float middle, float wide, float high) => Paper.Box(name, buttons, new(anchor, 0), new(anchor, 0), new(middle - wide / 2, 30), new(middle + wide / 2, 30 + high));
            troops = Flat.Piece(Spot("Troops", 0, 62, 88, 62), MoveTroops, 0, 17);
            main = Flat.Piece(Spot("Main", .5f, 0, 134, 78), Act, 96, 20);
            map = Flat.Piece(Spot("Map", 1, -62, 88, 62), Rise, 72, 17);

            Text Beside(Transform toy, float x, float y) => Flat.Afloat(Flat.Write(toy, x, y, 60, 22, 17, Flat.Ink, true));
            gain = Beside(troops.transform, 72, -6);
            nowhere = Flat.Afloat(Flat.Write(buttons, 30, -32, -30, 84, 22, Flat.Ink, true, TextAnchor.MiddleCenter));
            nowhere.gameObject.SetActive(false);

            // What a tile makes and the troops on it are two things, and never share a phrase.
            info = Paper.Box("Info", buttons, Vector2.zero, new(1, 0), new(30, 138), new(-24, 222));
            tileName = Flat.Afloat(Flat.OneLine(Flat.Write(info, 0, 0, -6, 34, 26, Flat.Ink, true), 15));
            tileState = Flat.Afloat(Flat.Write(info, 60, 1, -6, 32, 17, Flat.Ink, true, TextAnchor.MiddleRight));
            (Text, Text) Lines(RectTransform on) => (Flat.Afloat(Flat.Write(on, 0, 0, 200, 22, 17, Flat.Ink, true)), Flat.Afloat(Flat.Write(on, 0, 21, 200, 20, 15, Flat.Soft)));
            goods = Pieces.Put(info, Pieces.Kind.Wood, 0, 44, 32);
            Flat.Shade(goods);
            (makes, makesMore) = Lines(Paper.At(info, 40, 40, 150, 44, "Makes"));
            Flat.Round(Paper.Box("Between", info, new(.5f, 1), new(.5f, 1), new(9, -82), new(10.5f, -42)), Flat.Line, .75f, false, false);
            var right = Paper.Box("Right", info, new(.5f, 1), Vector2.one, new(25, -84), new(0, -40));
            guards = Flat.Troops(right, 0, 3, 36);
            troopsSay = Paper.At(right, 80, 0, 90, 44, "Say");
            Text heading;
            (heading, troopsMore) = Lines(troopsSay);
            heading.text = "Troops";

            // Instead of the buttons while choosing where a rail goes.
            place = Paper.Box("Place", safe, Vector2.zero, new(1, 0), new(16, 30), new(-16, 150));
            placeWords = Flat.Afloat(Paper.Box("Words", place, new(0, 1), Vector2.one, new(0, -40), Vector2.zero), 18);
            Flat.Button(Paper.Box("Cancel", place, Vector2.zero, new(.36f, 0), new(0, 6), new(-5, 62)), "Cancel", Flat.Plain, Close);
            layRail = Flat.Button(Paper.Box("Lay", place, new(.36f, 0), new(1, 0), new(5, 6), new(0, 62)), "Lay rail", Flat.Main, () =>
            {
                var to = route == null ? -1 : route[route.Count - 1];
                if (!Battle.LayRail(Me, route)) return;
                Pass("rail", tile: to);
                Close();
                Say("Rail laid. Troops can ride both ways");
            });
            place.gameObject.SetActive(false);
        }

        static void Press(RectTransform on, Action what)
        {
            var b = on.gameObject.AddComponent<Button>();
            b.transition = Selectable.Transition.None;
            b.onClick.AddListener(() => what());
        }

        /// Things to choose from, over the darkened scene.
        RectTransform SheetUp(string name, float height)
        {
            var at = Paper.Box(name, Canvas, Vector2.zero, new(1, 0), new(0, -40), new(0, height));
            at.gameObject.AddComponent<Image>().color = Color.clear;
            var close = Paper.Box("Close", at, Vector2.one, Vector2.one, new(-54, -54), new(-16, -16));
            Flat.Round(close, Flat.Mist, 19);
            Pieces.Put(close, Pieces.Kind.Cross, 7, 7, 24);
            Press(close, Close);
            at.gameObject.SetActive(false);
            return at;
        }

        // ---- the one thing to do here

        /// Sends some troops in, or opens the things to build.
        void Act()
        {
            if (!Present) return;
            var at = Battle.Commanders[Me].At;
            if (Battle.CanTake(Me))
            {
                // Nor are they meant for this.
                if (Time.unscaledTime - struck < .5f || !Battle.Take(Me)) return;
                Pass("take");
                Say($"{Battle.R.DropTroops:0} troops joined you");
                struck = Time.unscaledTime;
                freshAt = 0;
                return;
            }
            if (Battle.Blocks[at].Owner == Me)
            {
                // The last taps of an attack are not meant for building.
                if (Time.unscaledTime - struck > 1) Show(Menu.Build, at);
                return;
            }
            if (!Battle.Attack(Me, Battle.R.Hit)) return;
            Pass("attack", Battle.R.Hit, at);
            struck = Time.unscaledTime;
            freshAt = 0;
        }

        void Here()
        {
            var on = Playing && !away && placing < 0 && menu is Menu.None or Menu.Tile;
            if (buttons.gameObject.activeSelf != on) buttons.gameObject.SetActive(on);
            if (!on) return;
            var me = Battle.Commanders[Me];
            var b = Battle.Blocks[me.At];
            var (own, has, toll) = (b.Owner == Me, Mathf.FloorToInt(me.Army), Battle.Toll(b, Me));
            var above = Orbit.Distance > 700;
            map.Look(above ? Pieces.Kind.Troop : Pieces.Kind.Map, above ? "Back" : "Map");
            troops.Look(default, "Troops", own && Present);
            // Only the tile under the player's feet can be worked on.
            var about = menu == Menu.Tile ? Battle.Blocks[chosen] : b;
            var works = about == b && Present;
            if (main.gameObject.activeSelf != works) main.gameObject.SetActive(works);
            // Nowhere to be found, so there is no tile to speak of.
            var lost = !Present && menu != Menu.Tile;
            if (info.gameObject.activeSelf == lost) info.gameObject.SetActive(!lost);
            if (nowhere.gameObject.activeSelf != lost) nowhere.gameObject.SetActive(lost);
            if (lost && nowhere.text != trouble) nowhere.text = trouble;
            troops.Number.text = has.ToString();
            // Waiting here, or at the other stops of the rail.
            var waiting = own && Present ? Battle.Stops(b.Id).Append(b.Id).Where(i => Battle.Blocks[i].Linked).Sum(i => Mathf.Max(0, Mathf.FloorToInt(Battle.Blocks[i].Troops - Battle.R.Keep))) : 0;
            var gains = waiting > 0 && has < Battle.R.ArmyMost - 1;
            if (gain.gameObject.activeSelf != gains) gain.gameObject.SetActive(gains);
            if (gains) gain.text = $"+{waiting}";

            if (Battle.CanTake(Me)) main.Look(Pieces.Kind.Troop, "Pick up");
            else if (own) main.Look(Pieces.Kind.House, "Build", b.Linked);
            else if (b.Home >= 0 || Battle.Walled(b, Me)) main.Look(Pieces.Kind.Lock, "Closed", false);
            else main.Look(Pieces.Kind.Attack, "Attack", Battle.CanAttack(Me));

            var free = about.Home >= 0 ? "Can't be taken" : Battle.Walled(about, Me) ? "Needs a mortar" : null;
            Tell(about, Battle.Drop == about.Id ? $"{Battle.R.DropTroops:0} to pick up" : about.Owner == Me ? about.Linked ? Stands(about) : $"Lost in {Lasts(Battle.CutLeft(about))}"
                : free ?? (about != b ? "" : Battle.Guarded(me) ? "Beat them first" : has < 2 ? "Out of troops" : $"Takes {toll} troops"));
        }

        /// What is built somewhere, in a few words.
        static string Stands(Battle.Block b) => string.Join(", ", b.Built.Distinct().Select(k =>
        {
            var (many, better, name) = (b.Built.Count(x => x == k) > 1, b.Better.Contains(k), KindNames[(int)k]);
            return (many ? "2 " : "") + (better ? many ? "better " + name.ToLower() : "Better " + name.ToLower() : many ? name.ToLower() : name) + (many ? "s" : "");
        }));

        /// What a tile makes, and apart from it, who is on it.
        void Tell(Battle.Block b, string state)
        {
            void Put(Text on, string words) { if (on.text != words) on.text = words; }
            var (own, r) = (b.Owner == Me, Battle.R);
            Put(tileName, b.Home == Me ? "Your home" : b.Home >= 0 ? $"{Title(b.Home)}' home" : b.Name ?? (own ? "Your tile" : b.Owner >= 0 ? "Rival tile" : "Open land"));
            Put(tileState, state);
            tileName.rectTransform.offsetMax = new(state == "" ? -6 : -20 - tileState.preferredWidth, tileName.rectTransform.offsetMax.y);
            var all = b.Home >= 0 ? r.HomeMakes : 0;
            var idle = own && !b.Linked;
            goods.enabled = b.Makes >= 0;
            if (goods.enabled) goods.sprite = Pieces.Get(Pieces.Goods(b.Makes));
            makes.transform.parent.GetComponent<RectTransform>().anchoredPosition = new((goods.enabled ? 40 : 0) + 75, -62);
            Put(makes, idle ? "Makes nothing" : b.Makes >= 0 ? $"Makes {GoodsNames[b.Makes]}" : all > 0 ? "Makes everything" : b.Landmark ? $"Counts as {r.LandmarkCounts} tiles" : "Makes nothing");
            Put(makesMore, idle ? "cut off from home" : b.Makes >= 0 ? $"{Rate(Battle.Yield(b))} an hour" : all > 0 ? $"{Rate(all)} of each an hour" : b.Landmark ? "and raises more troops" : "");
            var seen = Battle.Sees(Me, b);
            guards.Tell(seen ? Count(b) : "?", TroopsColor(b));
            Put(troopsMore, !seen ? "too far to see" : idle ? "stuck here" : own ? "on guard" : "defending");
            troopsSay.anchoredPosition = new(guards.Wide + 12 + troopsSay.pivot.x * 90, troopsSay.anchoredPosition.y);
        }

        /// Everything is told in real time: an hour here is an hour on the clock.
        string Rate(float perSecond) => $"{perSecond * 3600 / Battle.R.Pace:0}";
        string Lasts(float seconds)
        {
            var minutes = Mathf.CeilToInt(seconds * Battle.R.Pace / 60);
            return minutes < 60 ? $"{minutes} min" : minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60} min";
        }
        static string Title(string words) => char.ToUpper(words[0]) + words.Substring(1);
        string NameOf(Battle.Block b) => b.Name ?? (b.Makes >= 0 ? $"{Title(GoodsNames[b.Makes])} tile" : "Plain tile");
        string Small(Battle.Block b) => b.Home == Me ? "your home" : b.Name ?? (b.Makes >= 0 ? $"your {GoodsNames[b.Makes]} tile" : "a tile of yours");

        // ---- building

        void BuildSheet()
        {
            buildSheet = SheetUp("Build sheet", 352);
            Flat.Write(buildSheet, 22, 18, 200, 34, 24, Flat.Ink, true).text = "Build";
            for (var i = 0; i < 5; i++)
            {
                var k = i;
                var at = Paper.Box(KindNames[i], buildSheet, new(i / 5f, 1), new((i + 1) / 5f, 1), new(i == 0 ? 12 : 3, -162), new(i == 4 ? -12 : -3, -62));
                var o = choices[i] = new Choice { back = Flat.Round(at, Flat.White, 16) };
                o.picture = Pieces.Put(at, Pieces.Kind.House + i, 0, 4, 66);
                (o.picture.rectTransform.anchorMin, o.picture.rectTransform.anchorMax) = (new(.5f, 1), new(.5f, 1));
                (o.picture.rectTransform.offsetMin, o.picture.rectTransform.offsetMax) = (new(-34, -72), new(34, -4));
                o.name = Flat.Write(at, 0, 72, -1, 22, 15, Flat.Ink, true, TextAnchor.MiddleCenter);
                o.name.text = KindNames[i];
                Press(at, () =>
                {
                    picked = k;
                    FillBuild();
                });
            }
            pickedWords = Flat.Write(buildSheet, 22, 172, -22, 30, 17, Flat.Soft, false, TextAnchor.MiddleCenter);
            for (var k = 0; k < 3; k++)
            {
                priceDots[k] = Pieces.Put(buildSheet, Pieces.Kind.Wood, 0, 210, 38);
                prices[k] = Flat.Write(buildSheet, 0, 210, 50, 38, 21, Flat.Ink, true);
                foreach (var r in new[] { priceDots[k].rectTransform, prices[k].rectTransform }) (r.anchorMin, r.anchorMax) = (new(.5f, 1), new(.5f, 1));
            }
            buildIt = Flat.Button(Paper.At(buildSheet, 20, 264, -20, 58, "Do"), "", Flat.Main, Raise, 21);
        }

        void FillBuild()
        {
            var (r, me, b) = (Battle.R, Battle.Commanders[Me], Battle.Blocks[chosen]);
            for (var i = 0; i < 5; i++)
            {
                var fits = Battle.Hinders(Me, b, (Battle.Kind)i) == null;
                choices[i].back.color = i == picked ? Flat.Mist : new Color32(255, 255, 255, 0);
                choices[i].picture.color = new Color(1, 1, 1, fits ? 1 : .28f);
                choices[i].name.color = fits ? Flat.Ink : Flat.Gray;
            }
            var kind = (Battle.Kind)picked;
            var no = Battle.Hinders(Me, b, kind);
            var better = no == null && Battle.Upgrades(b, kind);
            pickedWords.text = no ?? (better ? kind switch
            {
                Battle.Kind.House => $"Raises {Rate(r.HouseGrows * (r.BetterTimes - 1) * b.Built.Count(k => k == kind))} more troops an hour here",
                Battle.Kind.Walls => "Twice as hard to break",
                Battle.Kind.Mortar => "Breaks walls twice as fast",
                _ => $"Makes twice as much {GoodsNames[b.Makes]} here",
            } : kind switch
            {
                Battle.Kind.House => $"Raises {Rate(r.HouseGrows)} more troops an hour here",
                Battle.Kind.Walls => "Nobody gets in without a mortar",
                Battle.Kind.Mortar => "Breaks walls up to two tiles away",
                Battle.Kind.Mill => $"Makes {r.MillTimes:0} times as much {GoodsNames[b.Makes]} here",
                _ => "Joins two tiles, so troops can ride between them",
            });
            var price = Battle.PriceAt(kind, b);
            var kinds = Enumerable.Range(0, 4).Where(k => price[k] > 0).ToArray();
            var wait = 0f;
            for (var i = 0; i < 3; i++)
            {
                (priceDots[i].enabled, prices[i].enabled) = (i < kinds.Length && no == null, i < kinds.Length && no == null);
                if (i >= kinds.Length) continue;
                var k = kinds[i];
                var lacks = price[k] - Battle.Stock[Me][k];
                wait = Mathf.Max(wait, lacks / Battle.Income(Me, k));
                priceDots[i].sprite = Pieces.Get(Pieces.Goods(k));
                (prices[i].text, prices[i].color) = (price[k].ToString("0"), lacks <= 0 ? Flat.Ink : Flat.Bad);
                var x = (i - kinds.Length / 2f) * 98 + 6;
                priceDots[i].rectTransform.anchoredPosition = new(x + priceDots[i].rectTransform.pivot.x * 38, priceDots[i].rectTransform.anchoredPosition.y);
                prices[i].rectTransform.anchoredPosition = new(x + 44 + prices[i].rectTransform.pivot.x * 50, prices[i].rectTransform.anchoredPosition.y);
            }
            buildIt.Words.text = no != null ? "Not here" : wait > 0 ? $"Enough in {Lasts(wait)}" : kind == Battle.Kind.Rail ? "Choose where to" : $"{(better ? "Improve" : "Build")} {(kind == Battle.Kind.Walls ? "walls" : KindNames[picked].ToLower())}";
            buildIt.Allow(no == null && wait <= 0);
        }

        /// Builds here. A rail still needs somewhere to go.
        void Raise()
        {
            var (at, kind) = (chosen, (Battle.Kind)picked);
            if (kind != Battle.Kind.Rail && !Battle.Build(Me, Battle.Blocks[at], kind)) return;
            if (kind != Battle.Kind.Rail) Pass("build", kind: picked);
            Close();
            if (kind != Battle.Kind.Rail) return; // it pops up right there
            (placing, chosen) = (picked, at);
            if (Orbit.Distance < 700) (Orbit.Distance, Orbit.Heading) = (2600, 0);
        }

        void FillPlace()
        {
            var on = placing >= 0;
            if (place.gameObject.activeSelf != on) place.gameObject.SetActive(on);
            if (!on) return;
            var track = route == null ? 0 : Battle.Track(route);
            layRail.Allow(track > 0 && Battle.Affords(Me, Battle.R.Rail, track));
            placeWords.text = route == null ? "Tap one of your tiles"
                : track == 0 ? "These are joined already" : string.Join(", ", Enumerable.Range(0, 4).Where(k => Battle.R.Rail[k] > 0).Select(k => $"{Battle.R.Rail[k] * track:0} {GoodsNames[k]}"));
        }

        // ---- moving troops

        void TroopSheet()
        {
            troopSheet = SheetUp("Troop sheet", 318);
            Flat.Write(troopSheet, 22, 18, -60, 34, 24, Flat.Ink, true).text = "Troops";
            for (var i = 0; i < 4; i++)
            {
                var k = i;
                var chip = Paper.At(troopSheet, 16, 64, 84, 70, $"Stop {i}");
                var o = stops[i] = new Stop { at = chip, face = Flat.Round(chip, Flat.Mist, 16) };
                o.count = Flat.Write(chip, 4, 6, -4, 34, 22, Flat.Ink, true, TextAnchor.MiddleCenter);
                o.name = Flat.OneLine(Flat.Write(chip, 5, 40, -5, 22, 13, Flat.Soft, false, TextAnchor.MiddleCenter), 9);
                Press(chip, () => From(stops[k].tile));
            }
            amounts = Paper.Box("Amounts", troopSheet, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            (Text count, Text label) Side(float from)
            {
                var half = Paper.Box("Side", amounts, new(from, 1), new(from + .5f, 1), new(10, -142), new(-10, -62));
                return (Flat.Write(half, 0, 0, -1, 50, 42, Flat.Ink, true, TextAnchor.MiddleCenter), Flat.OneLine(Flat.Write(half, 0, 50, -1, 22, 15, Flat.Soft, false, TextAnchor.MiddleCenter)));
            }
            (hereCount, stays) = Side(0);
            (withCount, _) = Side(.5f);
            withCount.transform.parent.GetChild(1).GetComponent<Text>().text = "with you";
            var at = Paper.At(amounts, 28, 150, -28, 52, "Split");
            at.gameObject.AddComponent<Image>().color = Color.clear;
            Flat.Round(Paper.Box("Track", at, new(0, .5f), new(1, .5f), new(0, -6), new(0, 6)), Flat.Line, 6, false, false);
            var runs = Paper.Box("Runs", at, Vector2.zero, Vector2.one, new(20, 0), new(-20, 0));
            var knob = Paper.Box("Knob", runs, new(.5f, 0), new(.5f, 1), new(-22, 4), new(22, -4));
            Flat.Round(knob, Flat.White, 22, true);
            Flat.Round(Paper.Box("Dot", knob, Vector2.zero, Vector2.one, new(5, 5), new(-5, -5)), Colors[Me], 17, false, false);
            split = at.gameObject.AddComponent<Slider>();
            (split.handleRect, split.wholeNumbers, split.transition) = (knob, true, Selectable.Transition.None);
            split.onValueChanged.AddListener(_ => FillTroops());
            for (var i = 0; i < 3; i++)
            {
                var k = i;
                var at3 = Paper.Box(Shares[i], amounts, new(i / 3f, 1), new((i + 1) / 3f, 1), new(i == 0 ? 20 : 4, -248), new(i == 2 ? -20 : -4, -210));
                shares[i] = Flat.Round(at3, Flat.Mist, 14);
                Flat.Write(at3, 0, 0, -1, 38, 16, Flat.Ink, true, TextAnchor.MiddleCenter).text = Shares[i];
                Press(at3, () =>
                {
                    PlayerPrefs.SetInt("troops.share", k);
                    split.value = Share(k);
                });
            }
            troopAct = Flat.Button(Paper.At(amounts, 20, 264, -20, 58), "", Flat.Main, () =>
            {
                var moved = Mathf.RoundToInt(split.value) - Mathf.FloorToInt(Battle.Commanders[Me].Army);
                if (!Battle.Move(Me, moved, source)) return;
                Pass("move", moved, source);
                if (source != Battle.Commanders[Me].At) foreach (var stop in Battle.Stops(source).Append(source)) marks[stop].rodeAt = Time.time;
                Close();
            }, 21);
        }

        static readonly string[] Shares = { "Leave all", "Half", "Take all" };
        readonly Image[] shares = new Image[3];

        /// How many would be with the player after one of those. Taking all leaves a few on guard.
        int Share(int which)
        {
            var (b, with) = (Battle.Blocks[source], Mathf.FloorToInt(Battle.Commanders[Me].Army));
            var goes = which == 0 ? 0 : which == 1 ? (with + Mathf.FloorToInt(b.Troops)) / 2 : with + Battle.Gift(Me, b);
            return Mathf.Clamp(goes, 0, (int)split.maxValue);
        }

        /// Opens the troop sheet, set to what was chosen last if that moves anyone.
        void MoveTroops()
        {
            Show(Menu.Troops, Battle.Commanders[Me].At);
            // This tile, then the fullest of the others on its rail.
            var tiles = Battle.Stops(chosen).OrderByDescending(i => Battle.Blocks[i].Troops).Take(3).Prepend(chosen).ToArray();
            var joined = tiles.Length > 1;
            for (var i = 0; i < 4; i++)
            {
                var o = stops[i];
                o.at.gameObject.SetActive(joined && i < tiles.Length);
                if (!joined || i >= tiles.Length) continue;
                var b = Battle.Blocks[o.tile = tiles[i]];
                var wide = (Canvas.GetComponent<RectTransform>().rect.width - 40 - 8 * (tiles.Length - 1)) / tiles.Length;
                (o.at.offsetMin, o.at.offsetMax) = (new(20 + i * (wide + 8), o.at.offsetMin.y), new(20 + i * (wide + 8) + wide, o.at.offsetMax.y));
                o.name.text = i == 0 ? "Here" : b.Home == Me ? "Home" : NameOf(b);
                o.count.text = Mathf.FloorToInt(b.Troops).ToString();
            }
            (amounts.offsetMin, amounts.offsetMax) = (new(0, joined ? -80 : 0), new(0, joined ? -80 : 0));
            troopSheet.offsetMax = new(0, joined ? 440 : 360);
            From(Battle.Gift(Me, Battle.Blocks[chosen]) > 0 || !Battle.Blocks[chosen].Linked ? chosen : tiles.OrderByDescending(i => Battle.Gift(Me, Battle.Blocks[i])).First());
        }

        /// Picks whose troops to move.
        void From(int tile)
        {
            source = tile;
            var (b, me) = (Battle.Blocks[tile], Battle.Commanders[Me]);
            int with = Mathf.FloorToInt(me.Army), total = with + Mathf.FloorToInt(b.Troops), gift = Battle.Gift(Me, b);
            (split.minValue, split.maxValue) = (0, Mathf.Max(1, b.Linked ? Mathf.Min(total - 1, Battle.R.ArmyMost) : with));
            var last = PlayerPrefs.GetInt("troops.share", 2);
            split.SetValueWithoutNotify(!b.Linked ? with : Share(last) != with ? Share(last) : gift > 0 ? with + gift : with / 2);
            stays.text = !b.Linked ? "stuck here for now" : tile == chosen ? "stay here" : b.Home == Me ? "stay at home" : $"stay at {NameOf(b)}";
            foreach (var o in stops)
            {
                var on = o.tile == tile;
                (o.face.color, o.name.color, o.count.color) = on ? (Flat.White, Flat.Deep, Flat.Deep) : (Flat.Mist, Flat.Soft, Flat.Ink);
            }
            FillTroops();
        }

        void FillTroops()
        {
            if (menu != Menu.Troops) return;
            var (b, me) = (Battle.Blocks[source], Battle.Commanders[Me]);
            int with = Mathf.FloorToInt(me.Army), goes = Mathf.RoundToInt(split.value), moved = goes - with;
            withCount.text = goes.ToString();
            hereCount.text = (Mathf.FloorToInt(b.Troops) - moved).ToString();
            troopAct.Words.text = moved > 0 ? $"Grab {moved}" : moved < 0 ? source == chosen ? $"Leave {-moved}" : $"Send {-moved}" : b.Linked ? "Slide to move troops" : "Cut off: none can leave";
            for (var i = 0; i < 3; i++) shares[i].color = goes == Share(i) && moved != 0 ? Flat.White : Flat.Mist;
            troopAct.Allow(moved != 0);
        }

        // ---- opening and closing

        void Show(Menu what, int tile)
        {
            if (!Playing) return;
            (menu, chosen, placing, route) = (what, tile, -1, null);
            shade.gameObject.SetActive(Reading);
            troopSheet.gameObject.SetActive(what == Menu.Troops);
            buildSheet.gameObject.SetActive(what == Menu.Build);
            if (what == Menu.Build && Battle.Hinders(Me, Battle.Blocks[tile], (Battle.Kind)picked) != null)
                picked = Enumerable.Range(0, 5).First(i => Battle.Hinders(Me, Battle.Blocks[tile], (Battle.Kind)i) == null || i == 4);
            Here();
            Fill();
        }

        /// Tells about a tile.
        public void Choose(int tile) => Show(Menu.Tile, tile);

        void Close()
        {
            (menu, chosen, placing, route) = (Menu.None, -1, -1, null);
            foreach (var m in new[] { shade, troopSheet, buildSheet }) m.gameObject.SetActive(false);
            if (Battle != null) Here();
        }

        void Fill()
        {
            if (menu == Menu.Build) FillBuild();
            FillPlace();
        }

        void Rise()
        {
            if (Orbit.Distance > 700) Orbit.Distance = 150;
            else (Orbit.Distance, Orbit.Heading) = (5000, 0);
            Orbit.Center();
        }

        void Tap(Vector2 screen)
        {
            if (picking)
            {
                Pick(BlockAt(screen));
                return;
            }
            if (!Playing || Reading) return;
            var at = BlockAt(screen);
            if (at >= 0) Touch(at);
            else if (menu == Menu.Tile) Close();
        }

        /// What touching a tile on the map does.
        public void Touch(int at)
        {
            if (placing < 0)
            {
                if (menu == Menu.Tile && chosen == at) Close();
                else Choose(at);
                return;
            }
            if (at != chosen)
            {
                route = Battle.Route(Me, chosen, at);
                if (route == null) Say("Rail can only cross land you hold");
            }
            Fill();
        }

        // ---- keeping up

        void Say(string what)
        {
            if (what == said.text && Time.unscaledTime - saidAt < 4) return;
            (said.text, saidAt) = (what, Time.unscaledTime);
        }

        void Fit()
        {
            var area = Screen.safeArea;
            (safe.anchorMin, safe.anchorMax) = (new(area.xMin / Screen.width, area.yMin / Screen.height), new(area.xMax / Screen.width, area.yMax / Screen.height));
            var speaking = Time.unscaledTime - saidAt < 3.5f;
            if (note.gameObject.activeSelf != speaking) note.gameObject.SetActive(speaking);
            if (speaking)
            {
                var wide = Mathf.Min(said.preferredWidth + 36, 356) / 2;
                (note.offsetMin, note.offsetMax) = (new(-wide, note.offsetMin.y), new(wide, note.offsetMax.y));
            }
            var open = Battle != null && (Playing || picking) && !Reading;
            if (fades.gameObject.activeSelf != open) fades.gameObject.SetActive(open);
            if (Battle == null && buttons.gameObject.activeSelf) buttons.gameObject.SetActive(false);
            var told = Battle != null && !picking;
            if (strip.gameObject.activeSelf != told) foreach (var top in new[] { strip, clock.transform.parent }) top.gameObject.SetActive(told);
        }

        void Figures()
        {
            // Each blow is felt on the number it brings down.
            guards.At.localScale = Vector3.one * (1 + .16f * Mathf.Clamp01(1 - (Time.unscaledTime - struck) / .25f));
            if (Time.unscaledTime < freshAt) return;
            freshAt = Time.unscaledTime + .1f;
            var me = Battle.Commanders[Me];
            var b = Battle.Blocks[me.At];
            for (var k = 0; k < 4; k++) stock[k].text = Mathf.FloorToInt(Battle.Stock[Me][k]).ToString();
            var left = Mathf.CeilToInt(Battle.Left * Battle.R.Pace / 60);
            clock.text = left >= 60 ? $"{left / 60}h {left % 60:00}m" : $"{left} min";
            var ahead = Battle.Leader();
            leadBack.color = ahead < 0 ? Flat.Mist : Colors[ahead];

            // Walking off closes what was being read about a tile.
            if (menu == Menu.Tile && stick.Push.magnitude > .3f) Close();
            Here();
            // High up, dragging moves the map, so the joystick makes way.
            // With friends everyone really walks, and there is none.
            var steers = !Orbit.Aloft && !Online;
            if (stick.gameObject.activeSelf != steers) stick.gameObject.SetActive(steers);

            var foe = Battle.Commanders.FirstOrDefault(c => c.Team != Me && c.At == me.At && c.Army > 0);
            float Side(bool ours) => Battle.Commanders.Where(c => c.At == me.At && c.Team == Me == ours).Sum(c => c.Army);
            var fighting = Playing && !Reading && Orbit.Distance < 700 && Battle.Fighting(b) && me.Army > 0 && foe != null;
            if (fight.gameObject.activeSelf != fighting) fight.gameObject.SetActive(fighting);
            if (fighting)
            {
                mine.Tell(Mathf.CeilToInt(Side(true)).ToString(), Colors[Me]);
                theirs.Tell(Mathf.CeilToInt(Side(false)).ToString(), Colors[foe.Team]);
            }
            if (Playing && !Reading && Time.unscaledTime - warnedAt > 12)
            {
                var hit = Battle.Blocks.FirstOrDefault(x => x.Owner == Me && x.Id != me.At && (Battle.Fighting(x) && x.FoughtAt > x.ChangedAt + .1f || x.Walls > 0 && Battle.Time - x.HitAt < 1));
                var cut = Battle.Blocks.Count(x => x.Owner == Me && !x.Linked);
                if (hit != null) Warn(hit.Walls > 0 ? $"A mortar is breaking your walls at {Small(hit)}" : $"{Title(Small(hit))} is under attack");
                else if (cut > wasCut) Warn(cut == 1 ? "One of your tiles is cut off from home" : $"{cut} of your tiles are cut off from home");
                else
                {
                    // Once more when little time is left to join it again.
                    warnedOf.RemoveWhere(i => Battle.Blocks[i].Owner != Me || Battle.Blocks[i].Linked);
                    var soon = Battle.Blocks.FirstOrDefault(x => x.Owner == Me && !x.Linked && Battle.CutLeft(x) < Battle.R.CutLasts / 4 && !warnedOf.Contains(x.Id));
                    if (soon != null)
                    {
                        warnedOf.Add(soon.Id);
                        Warn($"{Title(Small(soon))} is cut off, and lost in {Lasts(Battle.CutLeft(soon))}");
                    }
                }
                wasCut = cut;
            }
            Fill();

            void Warn(string what)
            {
                warnedAt = Time.unscaledTime;
                Say(what);
            }
        }

        int wasCut;
        readonly HashSet<int> warnedOf = new();

        // ---- cards

        RectTransform Sheet(float height, float up = 0)
        {
            if (card != null) Destroy(card.gameObject);
            Close();
            card = Paper.Box("Card", panel, new(.5f, .5f), new(.5f, .5f), new(-160, -height / 2 + up), new(160, height / 2 + up));
            panel.gameObject.SetActive(true);
            panel.SetAsLastSibling();
            buttons.gameObject.SetActive(false);
            return card;
        }

        void Play()
        {
            Playing = true;
            if (!Started) clockAt = DateTime.UtcNow;
            panel.gameObject.SetActive(false);
            Here();
        }

        void Leave(RectTransform on, float y) => Flat.Button(Paper.At(on, 20, y, -20, 46), "Leave", Flat.Plain, Away, 18);

        void ShowIntro()
        {
            var c = Sheet(318);
            Pieces.Put(c, Pieces.Kind.Map, 110, 12, 100);
            Flat.Write(c, 20, 110, -20, 62, 22, Flat.Ink, true, TextAnchor.MiddleCenter).text = "Hold the most land when\nthe twelve hours are up";
            Flat.Button(Paper.At(c, 20, 188, -20, 56), "Start", Flat.Main, Play, 21);
            Leave(c, 256);
        }

        /// How things stand. The battle goes on behind it.
        void ShowPause()
        {
            if (!Playing || ended) return;
            var c = Sheet(Online ? 426 : 484);
            Flat.Write(c, 20, 20, -20, 34, 24, Flat.Ink, true, TextAnchor.MiddleCenter).text = $"{Lasts(Battle.Left)} left";
            Flat.Write(c, 20, 54, -20, 24, 16, Flat.Soft, false, TextAnchor.MiddleCenter).text = $"Most land wins. Landmarks count as {Battle.R.LandmarkCounts}.";
            Scores(c, 84, -1);
            // What the team has, and what it gains.
            var (has, grows) = Battle.Strength(Me);
            Flat.Round(Paper.At(c, 26, 176, -26, 1.5f), Flat.Line, .75f, false, false);
            void Line(float y, string what, string much)
            {
                Flat.Write(c, 26, y, -120, 30, 17, Flat.Ink).text = what;
                Flat.Write(c, 120, y, -26, 30, 17, Flat.Ink, true, TextAnchor.MiddleRight).text = much;
            }
            Line(186, "Your troops", $"{has:#,0}");
            Line(216, "More each hour", $"{float.Parse(Rate(grows)):#,0}");
            for (var k = 0; k < 4; k++)
            {
                Pieces.Put(c, Pieces.Goods(k), 24 + k * 70, 250, 26);
                Flat.Write(c, 53 + k * 70, 250, 44, 26, 17, Flat.Ink, true).text = Rate(Battle.Income(Me, k));
            }
            Flat.Button(Paper.At(c, 20, 292, -20, 56), "Back to the map", Flat.Main, Play, 21);
            if (!Online) Flat.Button(Paper.At(c, 20, 364, -20, 46), "Start a new battle", Flat.Plain, Again, 18);
            Leave(c, Online ? 364 : 422);
        }

        void Again()
        {
            if (Online) Matches.Leave();
            clockAt = default; // so that this one is not kept again on the way out
            Forget();
            Begin();
        }

        void Scores(RectTransform c, float y, int first)
        {
            for (var i = 0; i < Battle.Teams; i++)
            {
                Flat.Round(Paper.At(c, 26, y + 10 + i * 40, 20, 20), Colors[i], 10, false, false);
                Flat.OneLine(Flat.Write(c, 58, y + i * 40, -90, 40, 17, Flat.Ink, i == first)).text = People(i) is { Length: > 0 } people ? $"{Title(i)}: {people}" : Title(i);
                Flat.Write(c, 58, y + i * 40, -26, 40, 17, Flat.Ink, true, TextAnchor.MiddleRight).text = $"{Battle.Score(i)}";
            }
        }

        void End()
        {
            (ended, Playing) = (true, false);
            Close();
            Keep();
            var winner = Battle.Leader();
            var c = Sheet(390);
            Flat.Write(c, 20, 22, -20, 40, 30, Flat.Ink, true, TextAnchor.MiddleCenter).text = winner < 0 ? "It's a draw" : winner == Me ? "Your team won!" : $"{Title(winner)} won";
            Flat.Write(c, 20, 64, -20, 26, 16, Flat.Soft, false, TextAnchor.MiddleCenter).text = winner < 0 ? "Both hold as much land." : "Landmarks count as three tiles.";
            Scores(c, 104, winner);
            Flat.Button(Paper.At(c, 20, 246, -20, 56), "Play again", Flat.Main, Again, 21);
            Leave(c, 318);
        }
    }
}
