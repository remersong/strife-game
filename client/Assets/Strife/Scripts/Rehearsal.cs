#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Strife
{
    /// Plays a short game in the editor through the real buttons and server,
    /// saving a picture of each step. Run with Preview.Play.
    public class Rehearsal : MonoBehaviour
    {
        public const string Key = "strife-rehearsal";
        static bool Practicing, Online;
        int shot;
        float limit;

        void Update()
        {
            var game = FindFirstObjectByType<Game>();
            if (game != null && (int)limit != (int)(limit + Time.unscaledDeltaTime) && game.Selected != null)
                Debug.Log($"REHEARSAL {limit:0}s {1 / Time.smoothDeltaTime:0} fps, {game.Distance(game.Selected.lat, game.Selected.lng):0} m from {game.Selected.name}, player at {game.Player.position}");
            if (Time.unscaledDeltaTime > 1) Debug.Log($"REHEARSAL slow frame: {Time.unscaledDeltaTime:0.0} s, {limit:0} s in");
            if ((limit += Mathf.Min(1, Time.unscaledDeltaTime)) < 150) return;
            Debug.Log("REHEARSAL failed: took too long");
            EditorApplication.Exit(1);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Begin()
        {
            if (!SessionState.GetBool(Key, false)) return;
            SessionState.SetBool(Key, false);
            Server.SignOut();
            var which = Environment.GetEnvironmentVariable("STRIFE_REHEARSE");
            (Practicing, Online) = (which == "practice", which == "online");
            PlayerPrefs.DeleteKey("battle.mode");
            Matches.Leave();
            if (!Practicing && !Online) PracticeRound.StartWithout();
            new GameObject("Rehearsal").AddComponent<Rehearsal>();
        }

        async void Start()
        {
            var ok = false;
            try
            {
                DontDestroyOnLoad(gameObject);
                if (Practicing) await Battle();
                else if (Online) await Match();
                else await Play();
                ok = true;
            }
            catch (Exception e) { Debug.LogException(e); }
            Debug.Log(ok ? "REHEARSAL finished" : "REHEARSAL failed");
            EditorApplication.Exit(ok ? 0 : 1);
        }

        /// A practice battle: a few real moves by joystick, then the rest played fast.
        const float Quick = 48; // plays half a day in fifteen minutes

        async Awaitable Battle()
        {
            System.IO.File.Delete(System.IO.Path.Combine(Application.persistentDataPath, "practice.json"));
            await Until(() => Button("Play against computers") != null, "the first card");
            Press("Play against computers");
            await Awaitable.WaitForSecondsAsync(.5f);
            var round = FindFirstObjectByType<PracticeRound>();
            var game = FindFirstObjectByType<Game>();
            var orbit = FindFirstObjectByType<OrbitCamera>();
            FindFirstObjectByType<World.Sky>().Hour = 15;
            var canvas = round.Canvas.GetComponent<Canvas>();
            var cam = Camera.main;
            cam.targetTexture = new RenderTexture(1170, 2532, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            (canvas.renderMode, canvas.worldCamera, canvas.planeDistance) = (RenderMode.ScreenSpaceCamera, cam, 9);
            await Until(() => Button("Start") != null, "the rules");
            await Awaitable.WaitForSecondsAsync(6);
            await Picture("rules");
            Press("Start");
            (round.Speed, round.Alone, game.Stride) = (Quick, true, 28);
            var b = round.Battle;
            var home = b.Commanders[0].At;
            Check(b.Blocks[home].Owner == 0 && b.Commanders[0].Army > 30, "the army did not start at home");
            // Walk to a free block next door.
            var next = b.Blocks[home].Next.Select(i => b.Blocks[i]).First(x => x.Owner < 0 && x.Name == null);
            Check(next.Makes < 0 || b.Blocks.Count(x => x.Makes >= 0) <= 30, "too much land makes something");
            async Awaitable Walk(Practice.Battle.Block to)
            {
                await Until(() =>
                {
                    var way = Vector3.ProjectOnPlane(round.MiddleOf(to.Id) - game.Player.position, Vector3.up);
                    if (way.magnitude > 8) game.Steer(way.normalized);
                    return way.magnitude <= 8 || b.Commanders[0].At == to.Id && way.magnitude < 40;
                }, "walking to block " + to.Id);
            }
            await Walk(next);
            await Awaitable.WaitForSecondsAsync(1.5f);
            Check(next.Owner < 0, "a tile was taken without asking");
            await Picture("arrived");
            Card("Buttons/Main");
            await Awaitable.WaitForSecondsAsync(1.5f);
            Check(next.Owner < 0 && next.Troops == b.R.Neutral - b.R.Hit, "one tap should beat a few of them, for good");
            for (var i = 0; i < 9; i++) Card("Buttons/Main");
            await Awaitable.WaitForSecondsAsync(.2f);
            await Picture("taking");
            for (var i = 0; i < 20; i++) Card("Buttons/Main");
            Check(next.Owner == 0, "the block was not taken");
            Check(GameObject.Find("Build sheet") == null, "the last taps of the attack opened the things to build");
            await Awaitable.WaitForSecondsAsync(1.2f);
            b.Commanders[0].Army = Mathf.Floor(b.Commanders[0].Army);
            (next.Troops, b.Stock[0][0]) = (20, 45);
            await Awaitable.WaitForSecondsAsync(1);
            await Picture("first block");
            // Building, by touching the tray as a player would.
            var me = b.Commanders[0];
            var had = me.Army;
            Card("Buttons/Troops");
            await Awaitable.WaitForSecondsAsync(.5f);
            await Picture("grab");
            GameObject.Find("Amounts/Split").GetComponent<UnityEngine.UI.Slider>().value = had + 7;
            Press("Grab 7");
            Check(Mathf.Abs(me.Army - had - 7) < .1f, $"7 were grabbed, but {had} became {me.Army}");
            Card("Buttons/Troops");
            GameObject.Find("Amounts/Split").GetComponent<UnityEngine.UI.Slider>().value = Mathf.FloorToInt(me.Army) / 2;
            var (with, leaves) = (Mathf.FloorToInt(me.Army), Mathf.FloorToInt(me.Army) - Mathf.FloorToInt(me.Army) / 2);
            Press($"Leave {leaves}");
            Check(Mathf.FloorToInt(me.Army) == with - leaves, $"{leaves} of {with} were to be left, but {me.Army} remain");
            me.Army = 35;
            for (var k = 0; k < 4; k++) b.Stock[0][k] = 400;
            round.Choose(next.Id);
            await Awaitable.WaitForSecondsAsync(.5f);
            await Picture("about a tile");
            round.Touch(next.Id);
            Card("Buttons/Main");
            await Awaitable.WaitForSecondsAsync(.5f);
            await Picture("build");
            void Make(string kind)
            {
                if (GameObject.Find("Build sheet") == null) Card("Buttons/Main");
                Card("Build sheet/" + kind);
                GameObject.Find("Build sheet/Do").GetComponent<Button>().onClick.Invoke();
            }
            Make("House");
            Check(next.Built.Contains(Strife.Practice.Battle.Kind.House), "the house was not built");
            Make("Walls");
            Check(next.Walls > 0, "the walls were not built");
            Card("Buttons/Main");
            Card("Build sheet/Mortar");
            await Awaitable.WaitForSecondsAsync(.3f);
            await Picture("full tile");
            Check(!GameObject.Find("Build sheet/Do").GetComponent<Button>().interactable, "a third building is offered on a full tile");
            var stood = b.Stands(next);
            Card("Build sheet/Walls");
            await Awaitable.WaitForSecondsAsync(.3f);
            await Picture("improve");
            Make("Walls");
            Check(b.Stands(next) > stood * 1.9f && next.Built.Count == 2, "the walls were not improved");
            Make("Rail");
            await Awaitable.WaitForSecondsAsync(2);
            round.Touch(home);
            await Awaitable.WaitForSecondsAsync(.4f);
            await Picture("rail");
            Press("Lay rail");
            Check(next.Rails.Contains(home), "the rail was not laid");
            orbit.Distance = 150;
            // Fetching from the other end, and sending some back.
            (b.Blocks[home].Troops, next.Troops) = (80, 20);
            await Awaitable.WaitForSecondsAsync(.5f);
            Card("Buttons/Troops");
            Card("Troop sheet/Stop 1");
            await Awaitable.WaitForSecondsAsync(.5f);
            await Picture("by rail");
            var slide = GameObject.Find("Amounts/Split").GetComponent<UnityEngine.UI.Slider>();
            slide.value = 75;
            Press("Grab 40");
            Check(Mathf.FloorToInt(me.Army) == 75 && b.Blocks[home].Troops < 70, $"40 were to come by rail, but the army is {me.Army}");
            Card("Buttons/Troops");
            Card("Troop sheet/Stop 1");
            slide.value = 35;
            Press("Send 40");
            Check(Mathf.FloorToInt(me.Army) == 35 && b.Blocks[home].Troops > 79, "nothing was sent back");
            await Zooming(orbit, game);
            await Awaitable.WaitForSecondsAsync(1.5f);
            await Picture("built");
            // Water and the edge of the zone stop the player.
            for (var i = 0; i < 400; i++)
            {
                game.Steer(Vector3.right * 3);
                if (i % 40 == 0) await Awaitable.NextFrameAsync();
            }
            Check(!game.Blocked(game.Player.position), "the player walked off the board");
            // The rest, played by a rival mind at speed.
            var before = game.Player.position;
            round.Alone = false;
            round.Autopilot = new Practice.Rival(b, 0, new(), new System.Random(1));
            round.Speed = 12 * Quick;
            await Until(() => b.Time > 200, "the first minutes");
            round.Speed = Quick;
            await Awaitable.WaitForSecondsAsync(1.5f);
            await Picture("later");
            canvas.enabled = false;
            await Picture("bare street");
            canvas.enabled = true;
            Card("Buttons/Map");
            await Awaitable.WaitForSecondsAsync(3);
            await Picture("board");
            canvas.enabled = false;
            await Picture("bare board");
            canvas.enabled = true;
            Card("Buttons/Map");
            round.Speed = 12 * Quick;
            // Rivals rarely meet by chance, so one is brought over.
            await Until(() => b.Time > 300 && b.Blocks[me.At].Home < 0, "a place to meet a rival");
            var foe = b.Commanders.First(c => c.Team != 0);
            (foe.At, foe.X, foe.Y, foe.Army, me.Army) = (me.At, me.X, me.Y, 40, 60);
            round.Speed = .3f * Quick;
            await Awaitable.WaitForSecondsAsync(1.2f);
            await Picture("rival");
            round.Speed = 12 * Quick;
            await Until(() => b.Time > 420 && b.Blocks.Any(x => x.Owner == 0 && x.Linked && x.Home < 0 && !x.City && x.Next.Any(n => b.Blocks[n].Owner > 0 && b.Blocks[n].Home < 0)), "the middle of the battle");
            // How the team is doing.
            (round.Speed, round.Autopilot, orbit.Distance) = (.05f * Quick, null, 150);
            await Awaitable.WaitForSecondsAsync(.5f);
            Card("Clock");
            await Awaitable.WaitForSecondsAsync(.5f);
            await Picture("team card");
            Press("Back to the map");
            // Troops left at a landmark, with nobody else around.
            await Until(() => b.Drop >= 0, "troops left at a landmark");
            void Visit(int tile)
            {
                foreach (var c in b.Commanders.Where(c => c.Team != 0 && c.At == tile)) c.Army = 0;
                game.Player.position = round.MiddleOf(tile) + new Vector3(0, 0, -45);
                orbit.Heading = 0;
            }
            var spot = b.Drop;
            Visit(spot);
            await Until(() => me.At == spot, "reaching the troops");
            await Awaitable.WaitForSecondsAsync(1.5f);
            me.Army = 100;
            await Picture("drop");
            Card("Buttons/Map");
            await Awaitable.WaitForSecondsAsync(2.5f);
            await Picture("drop from above");
            Card("Buttons/Map");
            await Awaitable.WaitForSecondsAsync(1.5f);
            Card("Buttons/Main");
            Check(me.Army > 299 && b.Drop < 0, $"the troops were not picked up: {me.Army}");
            // Land far from everything else.
            var lone = b.Blocks.First(x => x.Owner < 0 && !x.Landmark && x.Next.All(n => b.Blocks[n].Owner != 0));
            (lone.Owner, lone.Linked, lone.Troops) = (0, false, 120);
            Visit(lone.Id);
            await Until(() => me.At == lone.Id, "reaching the lone tile");
            await Awaitable.WaitForSecondsAsync(1.5f);
            await Picture("cut off");
            Card("Buttons/Troops");
            await Awaitable.WaitForSecondsAsync(.5f);
            await Picture("cut off troops");
            Check(GameObject.Find("Amounts/Split").GetComponent<UnityEngine.UI.Slider>().maxValue <= me.Army, "troops can leave a tile that is cut off");
            Card("Troop sheet/Close");
            (lone.Owner, lone.Linked) = (-1, false);
            // A mortar next to a rival's walls, set up by hand.
            var gun = b.Blocks.First(x => x.Owner == 0 && x.Linked && x.Home < 0 && !x.City && x.Next.Any(n => b.Blocks[n].Owner > 0 && b.Blocks[n].Home < 0));
            var goal = b.Blocks[gun.Next.First(n => b.Blocks[n].Owner > 0 && b.Blocks[n].Home < 0)];
            (round.Speed, round.Autopilot, orbit.Distance) = (.4f * Quick, null, 420);
            for (var k = 0; k < 4; k++) (b.Stock[0][k], b.Stock[goal.Owner][k]) = (900, 900);
            gun.Built.Clear();
            goal.Built.Clear();
            goal.FoughtAt = gun.FoughtAt = -99;
            (goal.Walls, gun.Walls, goal.Linked) = (0, 0, true);
            Check(b.Build(goal.Owner, goal, Strife.Practice.Battle.Kind.Walls) && b.Build(0, gun, Strife.Practice.Battle.Kind.Mortar) && b.Build(0, gun, Strife.Practice.Battle.Kind.House), "the mortar could not be set up");
            var way = round.MiddleOf(goal.Id) - round.MiddleOf(gun.Id);
            orbit.Heading = Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg;
            game.Player.position = round.MiddleOf(gun.Id) - way.normalized * 40;
            await Awaitable.WaitForSecondsAsync(3.2f);
            Check(gun.Aim >= 0, $"the mortar does not fire: owner {gun.Owner}, linked {gun.Linked}, walls {goal.Walls}");
            await Picture("mortar");
            round.Choose(goal.Id);
            await Awaitable.WaitForSecondsAsync(.4f);
            await Picture("rival block");
            round.PlayItself();
            round.Speed = 30 * Quick;
            await Until(() => b.Over, "the end");
            await Until(() => Button("Play again") != null, "the result");
            await Picture("result");
            Press("Leave");
            await Until(() => Button("Play against computers") != null, "the first card again");
        }

        /// A match on the match server: making it, starting it, and a few moves that
        /// the server has to confirm.
        async Awaitable Match()
        {
            await Until(() => Button("Play with friends") != null, "the first card");
            var round = FindFirstObjectByType<PracticeRound>();
            var game = FindFirstObjectByType<Game>();
            FindFirstObjectByType<World.Sky>().Hour = 15;
            var canvas = round.Canvas.GetComponent<Canvas>();
            var cam = Camera.main;
            cam.targetTexture = new RenderTexture(1170, 2532, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            (canvas.renderMode, canvas.worldCamera, canvas.planeDistance) = (RenderMode.ScreenSpaceCamera, cam, 9);
            await Awaitable.WaitForSecondsAsync(5);
            await Picture("menu");
            Press("Play with friends");
            await Until(() => Button("Create a match") != null, "the door");
            GameObject.Find("Card/Name").GetComponent<UnityEngine.UI.InputField>().text = "Ada";
            await Awaitable.WaitForSecondsAsync(.5f);
            await Picture("door");
            Press("Create a match");
            await Until(() => Button("Each team needs") != null, "the match");
            // A friend joins from another phone, and they swap sides.
            var code = FindObjectsByType<UnityEngine.UI.Text>(FindObjectsSortMode.None).First(t => t.isActiveAndEnabled && System.Text.RegularExpressions.Regex.IsMatch(t.text, "^[A-Z]{5}$")).text;
            using (var ask = new UnityEngine.Networking.UnityWebRequest($"{Environment.GetEnvironmentVariable("STRIFE_MATCHES")}/matches/{code}/join", "POST"))
            {
                ask.uploadHandler = new UnityEngine.Networking.UploadHandlerRaw(System.Text.Encoding.UTF8.GetBytes("{\"name\":\"Bartholomew\"}"));
                ask.SetRequestHeader("Content-Type", "application/json");
                ask.SetRequestHeader("X-Strife-Key", Environment.GetEnvironmentVariable("STRIFE_KEY"));
                await ask.SendWebRequest();
                Check(ask.responseCode == 200, "the friend could not join");
            }
            await Until(() => Button("Pick the starting") != null, "the friend to show up");
            await Awaitable.WaitForSecondsAsync(.5f);
            await Picture("waiting");
            Card("Card/Team/Seat Ada");
            await Until(() => Button("Each team needs") != null, "switching teams");
            await Awaitable.WaitForSecondsAsync(.5f);
            foreach (var seat in FindObjectsByType<UnityEngine.UI.Button>(FindObjectsSortMode.None).Where(x => x.name == "Seat Bartholomew")) seat.onClick.Invoke();
            await Until(() => Button("Pick the starting") != null, "the friend to switch");
            Press("Pick the starting");
            await Awaitable.WaitForSecondsAsync(4);
            await Picture("picking");
            Check(!Button("Start the match").interactable, "it can start without homes");
            round.Pick(round.Battle.CityId);
            Check(round.Battle.Blocks[round.Battle.CityId].Owner < 0, "someone starts on a landmark");
            round.Pick(20);
            round.Pick(55);
            await Awaitable.WaitForSecondsAsync(1.5f);
            await Picture("picked");
            // Nowhere near, at first.
            PracticeRound.Pretend = () => (34.2, -118.5);
            Press("Start the match");
            await Until(() => Button("See the map") != null, "the battle");
            round = FindFirstObjectByType<PracticeRound>();
            game = FindFirstObjectByType<Game>();
            FindFirstObjectByType<World.Sky>().Hour = 15;
            canvas = round.Canvas.GetComponent<Canvas>();
            cam = Camera.main;
            cam.targetTexture = new RenderTexture(1170, 2532, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            (canvas.renderMode, canvas.worldCamera, canvas.planeDistance) = (RenderMode.ScreenSpaceCamera, cam, 9);
            await Awaitable.WaitForSecondsAsync(1);
            await Picture("setting off");
            Press("See the map");
            await Awaitable.WaitForSecondsAsync(3);
            await Picture("outside");
            var b = round.Battle;
            var me = b.Commanders[0];
            Check(me.Name == "Ada" && b.Commanders.Length == 2 && me.At == 55 && b.Blocks[55].Home == 0 && b.Blocks[20].Home == 1 && b.Blocks[55].Makes < 0 && b.Blocks[20].Makes < 0, "the match did not arrive as it should");
            Check(me.Army == 0 && GameObject.Find("Buttons/Main") == null && GameObject.Find("Joystick") == null, "someone far away can play, or has a joystick");
            var shapes = JsonUtility.FromJson<Places>(round.Blocks.text).blocks;
            void Stand(int tile) => PracticeRound.Pretend = () => (shapes[tile].lat, shapes[tile].lng);
            var home = b.Blocks[55];
            FindFirstObjectByType<OrbitCamera>().Distance = 150;
            Stand(55);
            await Awaitable.WaitForSecondsAsync(3);
            Card("Buttons/Troops");
            GameObject.Find("Amounts/Split").GetComponent<UnityEngine.UI.Slider>().value = 400;
            await Awaitable.WaitForSecondsAsync(.3f);
            Press("Grab 400");
            await Awaitable.WaitForSecondsAsync(3); // long enough for the server to have said how it is
            Check(Mathf.FloorToInt(me.Army) == 400, $"400 were grabbed, but the server says {me.Army}");
            await Picture("home");
            var next = home.Next.Select(i => b.Blocks[i]).First(x => x.Owner < 0 && x.Name == null && !x.City);
            Stand(next.Id);
            await Until(() => me.At == next.Id, "walking by GPS");
            await Awaitable.WaitForSecondsAsync(2);
            Card("Buttons/Main");
            for (var i = 0; i < 11; i++)
            {
                await Awaitable.WaitForSecondsAsync(.15f);
                Card("Buttons/Main");
                Check(Mathf.Abs(next.Troops - b.R.Neutral + b.R.Hit * (i + 2)) < .1f, $"after {i + 2} taps {next.Troops} are left");
            }
            await Awaitable.WaitForSecondsAsync(5);
            Check(Mathf.Abs(next.Troops - b.R.Neutral + b.R.Hit * 12) < .1f, $"the server counted the taps differently: {next.Troops} are left");
            await Picture("online");
            // Out of the app, a long walk, and back in far away.
            Game.Reload();
            await Awaitable.WaitForSecondsAsync(1);
            round = FindFirstObjectByType<PracticeRound>();
            await Until(() => round.Battle != null && round.Playing, "coming back to the match");
            Check(round.Battle.Commanders[0].At == next.Id && Mathf.Abs(round.Battle.Blocks[next.Id].Troops - next.Troops) < .1f, "coming back lost the attack");
        }

        /// Pinches and drags, as two fingers would.
        async Awaitable Zooming(OrbitCamera orbit, Game game)
        {
            async Awaitable Fingers(Vector2 a, Vector2 b, Vector2 moveA, Vector2 moveB, int count)
            {
                for (var i = 0; i < 12; i++)
                {
                    Touch Finger(int id, Vector2 at, Vector2 move) => new() { fingerId = id, position = at + move * i, deltaPosition = i == 0 ? Vector2.zero : move, phase = i == 0 ? TouchPhase.Began : TouchPhase.Moved };
                    var now = count == 1 ? new[] { Finger(0, a, moveA) } : new[] { Finger(0, a, moveA), Finger(1, b, moveB) };
                    orbit.Touches = () => now;
                    await Awaitable.NextFrameAsync();
                }
                orbit.Touches = () => new Touch[0];
                await Awaitable.WaitForSecondsAsync(1.2f);
            }
            float Off()
            {
                var at = Camera.main.WorldToViewportPoint(game.Player.position);
                return Vector2.Distance(at, new(.5f, .5f));
            }
            var size = new Vector2(Camera.main.pixelWidth, Camera.main.pixelHeight); // the pictures, not the editor's window
            var (start, step) = (orbit.Distance, new Vector2(0, size.y * .012f));
            // Both fingers in the joystick's part of the screen.
            await Fingers(size * new Vector2(.5f, .5f), size * new Vector2(.5f, .3f), -step * .6f, step * .6f, 2);
            Check(orbit.Distance > start * 1.5f, $"a pinch on the joystick does nothing: {start} to {orbit.Distance}");
            for (var i = 0; i < 3 && orbit.Distance < 4000; i++) await Fingers(size * new Vector2(.5f, .5f), size * new Vector2(.5f, .3f), -step * .6f, step * .6f, 2);
            Check(Off() < .06f, $"zoomed out, the player is {Off():0.00} from the middle");
            await Picture("zoomed out");
            await Fingers(size * new Vector2(.5f, .45f), default, new(size.x * .02f, 0), default, 1);
            Check(Off() > .1f, "dragging does not move the map");
            for (var i = 0; i < 6 && orbit.Distance > 300; i++) await Fingers(size * new Vector2(.5f, .42f), size * new Vector2(.5f, .38f), step, -step, 2);
            Check(orbit.Distance < 900 && Mathf.Abs(Camera.main.WorldToViewportPoint(game.Player.position).x - .5f) < .06f, $"zooming in does not end at the player: {orbit.Distance}");
            orbit.Touches = null;
            orbit.Distance = 150;
            await Awaitable.WaitForSecondsAsync(1);
        }

        /// Touches something that has no words on it.
        static void Card(string name) => GameObject.Find(name).GetComponent<UnityEngine.UI.Button>().onClick.Invoke();

        async Awaitable Play()
        {
            var game = FindFirstObjectByType<Game>();
            var orbit = FindFirstObjectByType<OrbitCamera>();
            game.Said += words => Debug.Log("REHEARSAL said: " + words);
            FindFirstObjectByType<World.Sky>().Hour = 15;
            var canvas = FindFirstObjectByType<Hud>().GetComponent<Canvas>();
            var cam = Camera.main;
            cam.targetTexture = new RenderTexture(1170, 2532, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            (canvas.renderMode, canvas.worldCamera, canvas.planeDistance) = (RenderMode.ScreenSpaceCamera, cam, 9);
            await Until(() => World.TileView.All.Count > 0, "the map");
            await Awaitable.WaitForSecondsAsync(6); // while the pieces stand up

            await Picture("name");
            Type("Your name", "x");
            Press("Start");
            await Until(() => !game.Busy, "the refused name");
            Check(game.At == Game.Stage.NeedsName, "a one-letter name was accepted");
            Type("Your name", "rehearsal_" + DateTime.UtcNow.ToString("MMddHHmmss"));
            Press("Start");
            await Until(() => game.At == Game.Stage.NeedsTeam, "signing in");
            await Picture("team");
            Type("Team name", "Echo " + DateTime.UtcNow.ToString("MMddHHmmss"));
            Press("Start the team");
            await Until(() => game.At == Game.Stage.Playing && game.Area != null, "the map");
            Check(game.Area.sites.Any(s => s.troops == -1), "distant troops should be unknown");
            await Awaitable.WaitForSecondsAsync(3);
            await Picture("map");

            // Push the joystick with a pretend finger, and see that the player goes that way.
            var stick = FindFirstObjectByType<Stick>();
            var knob = RectTransformUtility.WorldToScreenPoint(cam, stick.transform.position);
            var start = game.Player.position;
            var finger = new UnityEngine.EventSystems.PointerEventData(null) { pointerId = 7, position = knob, pressPosition = knob };
            finger.pointerPressRaycast = new() { module = canvas.GetComponent<GraphicRaycaster>() };
            stick.OnPointerDown(finger);
            finger.position = knob + new Vector2(400, 0);
            stick.OnDrag(finger);
            await Awaitable.WaitForSecondsAsync(1);
            await Picture("joystick");
            stick.OnPointerUp(finger);
            await Awaitable.WaitForSecondsAsync(1);
            var moved = game.Player.position - start;
            Check(Vector3.Dot(moved.normalized, cam.transform.right) > .95f && moved.magnitude is > 20 and < 80, $"the joystick moved the player by {moved}");
            GameObject.Find("Team").GetComponent<Button>().onClick.Invoke();
            Press("Hide the joystick");
            Check(!stick.gameObject.activeSelf, "the joystick did not hide");
            GameObject.Find("Team").GetComponent<Button>().onClick.Invoke();
            Press("Show the joystick");

            // Gather crates until there is enough to take a free block.
            foreach (var crate in game.Area.crates.OrderBy(c => game.Distance(c.lat, c.lng)).ToArray())
            {
                if (game.Area.carrying >= 120) break;
                var there = game.Site(crate.site);
                game.Select(there.id);
                if (Button("Walk there") != null)
                {
                    if (shot == 4) await Picture("far");
                    Press("Walk there");
                    if (shot == 5) { await Awaitable.WaitForSecondsAsync(1.2f); await Picture("walking"); }
                    await Until(() => game.Distance(there.lat, there.lng) < 50, "walking to " + there.name);
                    await Awaitable.WaitForSecondsAsync(1);
                }
                var before = game.Area.carrying;
                await Until(() => Button("Open the crate") != null, "the crate at " + there.name);
                if (shot == 6) { await Awaitable.WaitForSecondsAsync(2.5f); await Picture("crate"); }
                Press("Open the crate");
                await Until(() => game.Area.carrying == before + 20, "20 troops");
            }
            var block = game.Area.sites.Where(s => !s.city && string.IsNullOrEmpty(s.owner)).OrderBy(s => game.Distance(s.lat, s.lng)).First();
            game.Select(block.id);
            if (Button("Walk there") != null) Press("Walk there");
            await Until(() => game.Distance(block.lat, block.lng) < 50 && game.Site(block.id).troops >= 0, "scouting " + block.name);
            while (Button("Open the crate") != null) // crates come first on the card
            {
                Press("Open the crate");
                await Until(() => !game.Busy, "a crate on the way");
            }
            await Awaitable.WaitForSecondsAsync(3);
            await Picture("attack");
            Press("Attack with");
            await Until(() => game.Mine(game.Site(block.id)), "taking " + block.name);
            await Awaitable.WaitForSecondsAsync(1);
            await Picture("taken");
            await Until(() => Button("Pick up") != null, "the buttons for our own landmark");
            Check(game.Area.teams.Any(t => t.id == game.Me.team), "our team is missing from the map");
            await Awaitable.WaitForSecondsAsync(4);
            var there2 = game.Site(block.id).troops;
            Press("Pick up");
            await Until(() => game.Site(block.id).troops < there2, "picking troops up");
            Press("Leave");
            await Until(() => game.Area.carrying == 0, "leaving troops");
            game.Select(0);
            // The same from a real location: the stick takes over from GPS, and gives back.
            typeof(Game).GetProperty("Visiting").SetValue(game, false);
            var gps = (Mapbox.LocationModule.StaticLocationProvider)game.Location.DefaultLocationProvider;
            game.FollowGps();
            gps.SendLocationEvent();
            await Awaitable.NextFrameAsync();
            game.FollowGps();
            var real = game.Player.position;
            for (var i = 0; i < 40; i++)
            {
                game.Steer(Vector3.right);
                if (i == 20) gps.SendLocationEvent(); // must not pull the player back
                await Awaitable.NextFrameAsync();
            }
            Check(game.ByHand && (game.Player.position - real).x > 5, "the joystick did not take over from GPS");
            GameObject.Find("Team").GetComponent<Button>().onClick.Invoke();
            await Picture("gps team card");
            Press("Back to my real location");
            Check(!game.ByHand && (game.Player.position - real).magnitude < 1, "the player did not go back to the real location");
            GameObject.Find("Team").GetComponent<Button>().onClick.Invoke();
            await Picture("team card");
            Press("Back to the map");
            GameObject.Find("Round").GetComponent<Button>().onClick.Invoke();
            await Until(() => Button("Back to the map") != null, "the standings");
            await Picture("standings");
            Press("Back to the map");
            orbit.Distance = 3200;
            await Awaitable.WaitForSecondsAsync(4);
            await Picture("above");
        }

        static void Check(bool good, string problem)
        {
            if (!good) throw new Exception(problem);
        }

        [Serializable] class Places { public Spot[] blocks; }
        [Serializable] class Spot { public double lat, lng; }

        static async Awaitable Until(Func<bool> done, string what)
        {
            for (var end = Time.realtimeSinceStartup + 30; !done();)
            {
                Check(Time.realtimeSinceStartup < end, "waited too long for " + what);
                await Awaitable.NextFrameAsync();
            }
        }

        static UnityEngine.UI.Button Button(string words) =>
            FindObjectsByType<UnityEngine.UI.Button>(FindObjectsSortMode.None).FirstOrDefault(b => b.isActiveAndEnabled && (b is Paper.Push p && p.Words.text.StartsWith(words) || b is Flat.Push f && f.Words.text.StartsWith(words)));

        static void Press(string words)
        {
            var b = Button(words);
            Check(b != null, $"no button says \"{words}\"");
            Check(b.interactable, $"the button \"{words}\" is off");
            b.onClick.Invoke();
        }

        static void Type(string hint, string words) =>
            FindObjectsByType<InputField>(FindObjectsSortMode.None).First(f => ((Text)f.placeholder).text == hint).text = words;

        async Awaitable Picture(string name)
        {
            await Awaitable.WaitForSecondsAsync(.4f);
            await Awaitable.NextFrameAsync(); // batch mode has no end of frame
            var target = Camera.main.targetTexture;
            RenderTexture.active = target;
            var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            RenderTexture.active = null;
            Directory.CreateDirectory("Build");
            File.WriteAllBytes($"Build/play{shot++} {name}.png", image.EncodeToPNG());
            Debug.Log("REHEARSAL picture: " + name);
        }
    }
}
#endif
