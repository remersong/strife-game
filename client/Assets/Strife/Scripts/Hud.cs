using System;
using System.Globalization;
using System.Linq;
using Mapbox.BaseModule.Map;
using Strife.World;
using UnityEngine;
using UnityEngine.UI;

namespace Strife
{
    /// Everything drawn over the map: who you are and what you carry, the
    /// landmark you tapped, the standings, and joining the game.
    public class Hud : MonoBehaviour
    {
        public Game Game;
        public Pawn Pawn;
        public Font Bold, Plain;

        RectTransform safe, top, team, round, site, crateCall, join, sheet, toast, inJoin, inSheet, inSite;
        Text teamName, carrying, left, roundName, notice, said, siteName, siteAbout, siteCount, siteHint;
        Image teamDisc, siteDisc;
        Slider amount;
        Stick stick;
        Paper.Push first, second, openCrate, callCrate;
        string joinShown;
        float saidAt = -99;
        long shown;
        Color32 painted;

        void Awake()
        {
            (Paper.Bold, Paper.Plain) = (Bold, Plain);
            safe = Paper.Box("Safe area", transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            Plaques();
            Landmark();
            crateCall = Paper.Box("Crate in reach", safe, new(.5f, 0), new(.5f, 0), new(-110, 44), new(110, 98));
            callCrate = Paper.Button(crateCall, "Open the crate", Paper.Gold, () => Open(Game.CrateInReach()));
            Joystick();
            join = Panel("Join");
            sheet = Panel("Sheet");
            Toast();
            Game.Changed += Refresh;
            Game.Said += Say;
        }

        void Start() => Refresh();

        RectTransform Panel(string name)
        {
            // Dims the map, and catches touches meant for the panel.
            var r = Paper.Box(name, transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            r.gameObject.AddComponent<Image>().color = new Color(.14f, .08f, .05f, .35f);
            r.gameObject.SetActive(false);
            return r;
        }

        // ---- the top of the screen

        void Plaques()
        {
            team = Paper.Box("Team", safe, new(0, 1), new(0, 1), new(14, -70), new(222, -12));
            Paper.Card(team);
            teamDisc = Paper.Disc(team, 12, 12, 32, Paper.Gold);
            teamName = Paper.Write(Paper.At(team, 54, 10, -8, 18), 15, Paper.Faint);
            teamName.horizontalOverflow = HorizontalWrapMode.Overflow;
            carrying = Paper.Write(Paper.At(team, 54, 27, -8, 22), 19, Paper.Ink, bold: true);
            Press(team, () => ShowTeam());

            round = Paper.Box("Round", safe, Vector2.one, Vector2.one, new(-138, -70), new(-14, -12));
            Paper.Card(round);
            roundName = Paper.Write(Paper.At(round, 8, 10, -8, 18), 15, Paper.Faint, TextAnchor.UpperCenter);
            left = Paper.Write(Paper.At(round, 8, 27, -8, 22), 19, Paper.Ink, TextAnchor.UpperCenter, true);
            Press(round, ShowScores);

            notice = Paper.Write(Paper.Box("Notice", safe, new(0, 1), Vector2.one, new(30, -130), new(-30, -84)), 17, new(255, 250, 238, 255), TextAnchor.UpperCenter, true);
            notice.gameObject.AddComponent<Shadow>().effectColor = new Color(.2f, .12f, .08f, .8f);
        }

        static void Press(RectTransform on, Action press)
        {
            var b = on.gameObject.AddComponent<Button>();
            b.transition = Selectable.Transition.None;
            b.onClick.AddListener(() => press());
        }

        void Joystick()
        {
            var r = Paper.Box("Joystick", safe, Vector2.zero, Vector2.zero, new(18, 44), new(134, 160));
            var plate = Paper.Disc(r, 0, 0, 116, new(253, 245, 226, 150));
            plate.raycastTarget = true;
            var knob = Paper.Box("Knob", r, new(.5f, .5f), new(.5f, .5f), new(-26, -26), new(26, 26));
            Paper.Disc(knob, 0, 0, 52, Paper.Gold);
            stick = r.gameObject.AddComponent<Stick>();
            stick.Knob = knob;
        }

        void Toast()
        {
            top = Paper.Box("Top", transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            toast = Paper.Box("Toast", top, new(.5f, 1), new(.5f, 1), new(-165, -140), new(165, -84));
            Paper.Card(toast);
            said = Paper.Write(Paper.Box("Words", toast, Vector2.zero, Vector2.one, new(14, 4), new(-14, -4)), 16, Paper.Ink, TextAnchor.MiddleCenter);
            toast.gameObject.AddComponent<CanvasGroup>().blocksRaycasts = false;
            toast.gameObject.SetActive(false);
        }

        void Say(string words)
        {
            said.text = words;
            saidAt = Time.unscaledTime;
            top.SetAsLastSibling();
        }

        // ---- the landmark card

        void Landmark()
        {
            site = Paper.Box("Landmark", safe, Vector2.zero, new(1, 0), new(14, 34), new(-14, 250));
            Paper.Card(site);
            siteDisc = Paper.Disc(site, 16, 18, 30, Paper.Sheet);
            siteName = Paper.Write(Paper.At(site, 58, 12, -52, 26), 21, Paper.Ink, bold: true);
            siteName.resizeTextForBestFit = true;
            (siteName.resizeTextMinSize, siteName.resizeTextMaxSize) = (13, 21);
            siteAbout = Paper.Write(Paper.At(site, 58, 37, -52, 20), 15, Paper.Faint);
            var close = Paper.Box("Close", site, Vector2.one, Vector2.one, new(-50, -50), new(-4, -4));
            var cross = Paper.Write(close, 26, Paper.Faint, TextAnchor.MiddleCenter, true);
            (cross.text, cross.raycastTarget) = ("×", true);
            Press(close, () => Game.Select(0));

            inSite = Paper.At(site, 18, 70, -18, 130);
            siteCount = Paper.Write(Paper.At(inSite, 0, 0, 0, 22), 17, Paper.Ink);
            amount = Paper.Slide(Paper.At(inSite, 0, 24, 0, 34), Paper.Gold);
            amount.value = 1;
            amount.onValueChanged.AddListener(_ => Amounts());
            siteHint = Paper.Write(Paper.At(inSite, 0, 60, 0, 20), 14, Paper.Faint);
            first = Paper.Button(Paper.Box("First", inSite, Vector2.zero, new(.5f, 0), new(0, 0), new(-5, 46)), "", Paper.Red, First);
            second = Paper.Button(Paper.Box("Second", inSite, new(.5f, 0), new(1, 0), new(5, 0), new(0, 46)), "", Paper.Blue, Second);
            openCrate = Paper.Button(Paper.Box("Crate", inSite, Vector2.zero, new(1, 0), new(0, 0), new(0, 46)), "Open the crate", Paper.Gold,
                () => { if (Game.Selected != null) Open(Game.CrateAt(Game.Selected.id)); });
        }

        int Sending => Game.Area == null ? 0 : Mathf.RoundToInt(amount.value * Game.Area.carrying);
        int Taking => Game.Selected == null ? 0 : Mathf.RoundToInt(amount.value * Mathf.Max(0, Game.Selected.troops));
        bool Near => Game.Selected != null && Game.Distance(Game.Selected.lat, Game.Selected.lng) <= Game.Area.reach;

        void First()
        {
            if (Game.Selected is not { } s) return;
            if (!Near) Game.WalkTo(s);
            else _ = Game.Do(Game.Mine(s) ? "deposit" : "attack", s.id, Sending);
        }

        void Second()
        {
            if (Game.Selected is { } s) _ = Game.Do("collect", s.id, Taking);
        }

        void Open(Server.Crate c)
        {
            if (c != null) _ = Game.Do("claim", 0, 0, c.id);
        }

        void ShowSite()
        {
            var s = Game.Selected;
            site.gameObject.SetActive(s != null && Game.At == Game.Stage.Playing);
            if (s == null)
            {
                shown = 0;
                return;
            }
            if (shown != s.id) amount.SetValueWithoutNotify(1);
            shown = s.id;
            var owner = Game.Team(s.owner);
            siteDisc.color = owner == null ? Paper.Sheet : AreaMap.Teams[owner.color % AreaMap.Teams.Length];
            siteName.text = s.name;
            siteAbout.text = (s.city ? "City" : "Block") + (owner == null ? ", held by nobody" : Game.Mine(s) ? ", held by your team" : $", held by {owner.name}");
            Amounts();
        }

        /// Everything on the card that depends on distance or the slider.
        void Amounts()
        {
            if (Game.Selected is not { } s) return;
            bool near = Near, mine = Game.Mine(s), crate = near && Game.CrateAt(s.id) != null, open = Game.Open;
            int have = Game.Area.carrying, there = s.troops;
            var act = near && open && (have > 0 || mine && there > 0);
            siteCount.text = there >= 0 ? $"{there} troops here" : "Get closer to count the troops here";
            // A crate comes first: its troops are likely what the player needs next.
            openCrate.gameObject.SetActive(crate && open);
            amount.gameObject.SetActive(act && !crate);
            second.gameObject.SetActive(act && mine && !crate);
            first.gameObject.SetActive(!crate && (act || !near && Game.CanWalk));
            var half = second.gameObject.activeSelf;
            var f = (RectTransform)first.transform;
            (f.anchorMax, f.offsetMax) = (new(half ? .5f : 1, 0), new(half ? -5 : 0, 46));

            var tall = first.gameObject.activeSelf || openCrate.gameObject.activeSelf;
            var height = amount.gameObject.activeSelf ? 216 : tall ? 180 : 130;
            site.offsetMax = new(-14, 34 + height);
            inSite.offsetMin = new(18, -height + 16);
            ((RectTransform)siteHint.transform).anchoredPosition = new(0, amount.gameObject.activeSelf ? -72 : -36);

            if (!near)
            {
                siteHint.text = $"{Far(Game.Distance(s.lat, s.lng))} away. You need to be within {Game.Area.reach:0} m.";
                first.Words.text = "Walk there";
                first.Paint(Paper.Green);
                first.Allow(true);
                return;
            }
            if (!open) siteHint.text = Game.Area.closed ? "Closed for the night. Come back in the morning." : "This area isn't open yet.";
            else if (crate) siteHint.text = "There's a crate here.";
            else if (!act) siteHint.text = "You have no troops. Find a crate first.";
            else if (mine) siteHint.text = $"You're carrying {have}.";
            else if (Sending > there) siteHint.text = $"You'd take it, with {Sending - there} left to hold it.";
            else if (Sending == there) siteHint.text = "You'd take it, but with nobody left to hold it.";
            else siteHint.text = $"Not enough to take it. They'd have {there - Sending} left.";
            first.Paint(mine ? Paper.Green : Paper.Red);
            first.Words.text = mine ? $"Leave {Sending}" : $"Attack with {Sending}";
            second.Words.text = $"Pick up {Taking}";
            first.Allow(Sending > 0 && !Game.Busy);
            second.Allow(Taking > 0 && !Game.Busy);
            openCrate.Allow(!Game.Busy);
        }

        static string Far(float meters) => meters < 1000 ? $"{Mathf.Max(1, Mathf.RoundToInt(meters / 10)) * 10} m" : meters < 100000 ? $"{meters / 1000:0.0} km" : "Very far";

        // ---- joining

        RectTransform Fresh(RectTransform panel, ref RectTransform inside, float height, float up = 0)
        {
            if (inside != null) Destroy(inside.gameObject);
            inside = Paper.Box("Card", panel, new(.5f, .5f), new(.5f, .5f), new(-165, -height / 2 + up), new(165, height / 2 + up));
            Paper.Card(inside);
            panel.gameObject.SetActive(true);
            panel.SetAsLastSibling();
            return inside;
        }

        void ShowJoin(string which)
        {
            if (joinShown == which) return;
            joinShown = which;
            if (which == null)
            {
                join.gameObject.SetActive(false);
                return;
            }
            // Sits high, to leave room for the keyboard.
            if (which == "name")
            {
                var c = Fresh(join, ref inJoin, 272, 130);
                Paper.Write(Paper.At(c, 20, 20, -20, 52), 44, Paper.Red, TextAnchor.UpperCenter, true).text = "Strife";
                Paper.Write(Paper.At(c, 24, 80, -24, 44), 16, Paper.Ink, TextAnchor.UpperCenter).text = "Walk your neighborhood, gather troops, and take it with your friends.";
                var name = Paper.Field(Paper.At(c, 24, 136, -24, 48), "Your name", 20);
                Paper.Button(Paper.At(c, 24, 198, -24, 52), "Start", Paper.Red, () => _ = Game.SignIn(name.text.Trim()));
            }
            else
            {
                var c = Fresh(join, ref inJoin, 356, 130);
                Paper.Write(Paper.At(c, 24, 20, -24, 30), 24, Paper.Ink, bold: true).text = "Start a team";
                var name = Paper.Field(Paper.At(c, 24, 58, -24, 48), "Team name", 24);
                Paper.Button(Paper.At(c, 24, 116, -24, 52), "Start the team", Paper.Red, () => _ = Game.CreateTeam(name.text.Trim()));
                Paper.Write(Paper.At(c, 24, 188, -24, 30), 24, Paper.Ink, bold: true).text = "Or join your friends";
                var code = Paper.Field(Paper.At(c, 24, 226, -24, 48), "Team code", 12);
                Paper.Button(Paper.At(c, 24, 284, -24, 52), "Join", Paper.Blue, () => _ = Game.JoinTeam(code.text));
            }
        }

        // ---- sheets

        void CloseSheet() => sheet.gameObject.SetActive(false);

        void ShowTeam()
        {
            if (Game.Me == null) return;
            var c = Fresh(sheet, ref inSheet, !Game.Visiting && Game.ByHand ? 496 : 434);
            Paper.Write(Paper.At(c, 24, 20, -24, 30), 24, Paper.Ink, bold: true).text = Game.Me.team_name;
            Paper.Write(Paper.At(c, 24, 52, -24, 22), 16, Paper.Faint).text = $"You're {Game.Me.handle}";
            Paper.Write(Paper.At(c, 24, 80, -24, 22), 16, Paper.Ink, TextAnchor.UpperCenter).text = "Friends can join with this code:";
            Paper.Write(Paper.At(c, 24, 102, -24, 44), 34, Paper.Red, TextAnchor.MiddleCenter, true).text = Game.Me.join_code;
            Paper.Button(Paper.At(c, 24, 160, -24, 50), Game.Visiting ? "Play from where I am" : $"Visit {Game.AreaName} from here", Paper.Green, Game.SwitchPlace);
            var y = 222;
            Paper.Button(Paper.At(c, 24, y, -24, 50), Game.Joystick ? "Hide the joystick" : "Show the joystick", Paper.Blue, () => { Game.ToggleJoystick(); CloseSheet(); });
            y += 62;
            if (!Game.Visiting && Game.ByHand)
            {
                Paper.Button(Paper.At(c, 24, y, -24, 50), "Back to my real location", Paper.Gold, () => { Game.FollowGps(); CloseSheet(); });
                y += 62;
            }
            Paper.Button(Paper.At(c, 24, y, -24, 50), "Sign out", Paper.Wood, Game.SignOut);
            Paper.Button(Paper.At(c, 24, y + 78, -24, 50), "Back to the map", Paper.Red, CloseSheet);
        }

        async void ShowScores()
        {
            if (Game.Area == null) return;
            Server.Score[] scores;
            try { scores = (await Server.Scores(Game.Area.id)).scores; }
            catch (Server.Trouble t)
            {
                if (this != null) Say(t.Message);
                return;
            }
            if (this == null) return;
            var rows = scores.Take(8).ToArray();
            var c = Fresh(sheet, ref inSheet, 186 + Mathf.Max(1, rows.Length) * 44);
            Paper.Write(Paper.At(c, 24, 20, -24, 30), 24, Paper.Ink, bold: true).text = "Standings";
            Paper.Write(Paper.At(c, 24, 52, -20, 22), 14, Paper.Faint).text = "Hold cities to score. The final day counts triple.";
            if (rows.Length == 0) Paper.Write(Paper.At(c, 24, 96, -24, 30), 17, Paper.Ink).text = "No team has held a city yet.";
            for (var i = 0; i < rows.Length; i++)
            {
                var (s, y) = (rows[i], 90 + i * 44);
                Paper.Disc(c, 26, y + 5, 26, AreaMap.Teams[s.color % AreaMap.Teams.Length]);
                var name = Paper.Write(Paper.At(c, 64, y, -104, 24), 18, Paper.Ink, bold: s.team == Game.Me.team);
                name.text = s.name;
                Paper.Write(Paper.At(c, 64, y + 20, -104, 18), 13, Paper.Faint).text = s.cities == 1 ? "1 city" : $"{s.cities} cities";
                Paper.Write(Paper.At(c, 24, y + 4, -24, 26), 20, Paper.Ink, TextAnchor.UpperRight, true).text = s.points.ToString("0.0", CultureInfo.InvariantCulture);
            }
            Paper.Button(Paper.At(c, 24, 114 + Mathf.Max(1, rows.Length) * 44, -24, 50), "Back to the map", Paper.Red, CloseSheet);
        }

        // ---- keeping up

        void Refresh()
        {
            var playing = Game.At == Game.Stage.Playing;
            ShowJoin(Game.At == Game.Stage.NeedsName ? "name" : Game.At == Game.Stage.NeedsTeam ? "team" : null);
            team.gameObject.SetActive(playing);
            stick.gameObject.SetActive(playing && Game.Joystick);
            Pawn.Quick = Game.ByHand;
            round.gameObject.SetActive(playing && Game.Area != null);
            if (playing)
            {
                var color = AreaMap.Teams[Game.Me.color % AreaMap.Teams.Length];
                teamDisc.color = color;
                if (!painted.Equals(color)) Pawn.Paint(painted = color);
                teamName.text = Game.Me.team_name;
                carrying.text = Game.Area == null ? "Not in play" : $"{Game.Area.carrying} troops";
            }
            ShowSite();
        }

        void Update()
        {
            var area = Screen.safeArea;
            foreach (var r in new[] { safe, top })
                (r.anchorMin, r.anchorMax) = (new(area.xMin / Screen.width, area.yMin / Screen.height), new(area.xMax / Screen.width, area.yMax / Screen.height));

            var speaking = Time.unscaledTime - saidAt < 4;
            if (toast.gameObject.activeSelf != speaking) toast.gameObject.SetActive(speaking);
            notice.text = speaking ? "" : Notice();
            if (stick.gameObject.activeSelf)
            {
                Game.Steer(Quaternion.Euler(0, Horizon.Camera.transform.eulerAngles.y, 0) * new Vector3(stick.Push.x, 0, stick.Push.y));
                // Out of the way of the landmark card.
                var up = Game.Selected != null ? site.offsetMax.y + 14 : 44;
                var r = (RectTransform)stick.transform;
                (r.offsetMin, r.offsetMax) = (new(18, up), new(134, up + 116));
            }
            if (Game.At != Game.Stage.Playing || Game.Area == null)
            {
                crateCall.gameObject.SetActive(false);
                return;
            }
            var side = stick.gameObject.activeSelf ? 72 : 0;
            (crateCall.offsetMin, crateCall.offsetMax) = (new(-110 + side, 44), new(110 + side, 98));
            var ends = DateTimeOffset.Parse(Game.Area.ends_at, CultureInfo.InvariantCulture) - DateTimeOffset.Now;
            roundName.text = $"Round {Game.Area.round}";
            left.text = ends.TotalDays >= 1 ? $"{(int)ends.TotalDays}d {ends.Hours}h left" : ends.TotalMinutes >= 60 ? $"{(int)ends.TotalHours}h {ends.Minutes}m left" : $"{Math.Max(0, (int)ends.TotalMinutes)}m left";
            crateCall.gameObject.SetActive(Game.Selected == null && Game.CrateInReach() != null);
            callCrate.Allow(!Game.Busy);
            if (Game.Selected != null) Amounts();
        }

        string Notice()
        {
            if (Game.Map.InitializationStatus < InitializationStatus.ReadyForUpdates) return "Setting up the board";
            if (Game.At is Game.Stage.NeedsName or Game.Stage.NeedsTeam) return "";
            if (Game.Offline) return "Can't reach the game. Trying again.";
            if (!Game.Visiting && Game.Location.DefaultLocationProvider == null) return "Location is off. Turn it on for Strife in Settings.";
            if (!Game.Where(out _)) return "Finding you";
            if (Game.Looked && Game.Area == null) return $"You're outside {Game.AreaName}, the only place in play so far. You can visit it from your team card.";
            if (Game.Area is { closed: true }) return "Closed for the night";
            return "";
        }
    }
}
