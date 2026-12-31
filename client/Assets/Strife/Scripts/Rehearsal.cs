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
        int shot;
        float limit;

        void Update()
        {
            var game = FindFirstObjectByType<Game>();
            if ((int)limit != (int)(limit + Time.unscaledDeltaTime) && game.Selected != null)
                Debug.Log($"REHEARSAL {limit:0}s {1 / Time.smoothDeltaTime:0} fps, {game.Distance(game.Selected.lat, game.Selected.lng):0} m from {game.Selected.name}, player at {game.Player.position}");
            if ((limit += Time.unscaledDeltaTime) < 110) return;
            Debug.Log("REHEARSAL failed: took too long");
            EditorApplication.Exit(1);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Begin()
        {
            if (!SessionState.GetBool(Key, false)) return;
            SessionState.SetBool(Key, false);
            Server.SignOut();
            new GameObject("Rehearsal").AddComponent<Rehearsal>();
        }

        async void Start()
        {
            var ok = false;
            try
            {
                await Play();
                ok = true;
            }
            catch (Exception e) { Debug.LogException(e); }
            Debug.Log(ok ? "REHEARSAL finished" : "REHEARSAL failed");
            EditorApplication.Exit(ok ? 0 : 1);
        }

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

        static async Awaitable Until(Func<bool> done, string what)
        {
            for (var end = Time.realtimeSinceStartup + 30; !done();)
            {
                Check(Time.realtimeSinceStartup < end, "waited too long for " + what);
                await Awaitable.NextFrameAsync();
            }
        }

        static Paper.Push Button(string words) =>
            FindObjectsByType<Paper.Push>(FindObjectsSortMode.None).FirstOrDefault(b => b.isActiveAndEnabled && b.Words.text.StartsWith(words));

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
