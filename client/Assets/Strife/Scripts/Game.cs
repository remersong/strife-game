using System;
using System.Linq;
using Mapbox.BaseModule.Data.Vector2d;
using Mapbox.BaseModule.Map;
using Mapbox.Example.Scripts.Map;
using Mapbox.LocationModule;
using Mapbox.LocationModule.Helpers;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Strife
{
    /// What the player knows of the game, kept up to date with the server.
    /// Runs before the map starts.
    [DefaultExecutionOrder(-100)]
    public class Game : MonoBehaviour
    {
        public enum Stage { Connecting, NeedsName, NeedsTeam, Playing }

        const string VisitKey = "visit", StickKey = "joystick";
        const float Pause = 5; // seconds between looks at the map when nothing happens

        public MapboxMapBehaviour Map;
        public LocationProviderFactory Location;
        public Transform Player; // where the player really is
        public string AreaName;

        public Stage At { get; private set; }
        public Server.Me Me { get; private set; }
        public Server.Area Area { get; private set; } // null when none is near
        public Server.Site Selected { get; private set; }
        public bool Offline { get; private set; }
        public bool Looked { get; private set; } // has seen the map at least once
        public bool Busy { get; private set; }
        /// Whether the player was moved by hand, and so no longer follows GPS.
        public bool ByHand { get; private set; }
        /// Whether the practice joystick is out.
        public bool Joystick { get; private set; }
        /// Seeing the area from afar, instead of from where the phone is.
        public bool Visiting { get; private set; }

        public event Action Changed = delegate { };
        public event Action<string> Said = delegate { };

        LatitudeLongitude? walkingTo;
        long listening;
        bool stale;
        int looks;
        double seenLat, seenLng;
        Vector3 drawnAt;

        void Awake()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            Visiting = PlayerPrefs.GetInt(VisitKey, 1) == 1;
            (ByHand, Joystick) = (Visiting, PlayerPrefs.GetInt(StickKey, 1) == 1);
            if (PracticeRound.On) (Visiting, ByHand, Joystick) = (true, true, true);
            Location.LocationProviderType = Visiting ? LocationProviderType.StaticLocationProvider : LocationProviderType.UnityLocationProvider;
            At = Server.SignedIn ? Stage.Connecting : Stage.NeedsName;
        }

        async void Start()
        {
            if (PracticeRound.On) return; // it needs no server
            try { await Run(); }
            catch (OperationCanceledException) { } // the scene closed
        }

        async Awaitable Run()
        {
            while (true)
            {
                if (Server.SignedIn && !Busy) await Look();
                var next = Time.unscaledTime + Pause;
                stale = false;
                while (Time.unscaledTime < next && !stale) await Awaitable.NextFrameAsync(destroyCancellationToken);
            }
        }

        /// Fetches everything again.
        async Awaitable Look()
        {
            var ticket = ++looks;
            try
            {
                if (At != Stage.Playing)
                {
                    Me = await Server.WhoAmI();
                    At = string.IsNullOrEmpty(Me.team) ? Stage.NeedsTeam : Stage.Playing;
                }
                if (At == Stage.Playing && Where(out var here))
                {
                    var areas = await Server.Map(here.Latitude, here.Longitude);
                    if (Busy || ticket != looks || this == null) return; // out of date already
                    (seenLat, seenLng) = (here.Latitude, here.Longitude);
                    Area = areas.FirstOrDefault();
                    Looked = true;
                    if (Selected != null) Selected = Site(Selected.id);
                    if (Area != null && listening != Area.id) Listen(Area.id);
                }
                Offline = false;
            }
            catch (Server.Trouble t)
            {
                Offline = t.Code == "offline";
                if (t.Code == "not_signed_in") SignOut();
                else if (!Offline) Said(t.Message);
            }
            if (this != null) Changed();
        }

        async void Listen(long area)
        {
            listening = area;
            var stop = destroyCancellationToken;
            try
            {
                while (!stop.IsCancellationRequested && listening == area)
                {
                    try { await Server.Listen(area, Heard, stop); }
                    catch (Exception e) when (e is not OperationCanceledException && !stop.IsCancellationRequested) { } // tries again below
                    await Awaitable.WaitForSecondsAsync(5, stop);
                }
            }
            catch (Exception) when (stop.IsCancellationRequested) { }
        }

        void Heard(Server.Update u)
        {
            stale = true;
            var site = Site(u.site);
            if (site == null || u.team == Me.team) return;
            var ours = u.type == "attacked" || u.prev == Me.team;
            var who = Area.teams.FirstOrDefault(t => t.id == u.team)?.name ?? "Another team";
            if (u.type == "captured") Said(ours ? $"{who} took {site.name} from you" : $"{who} took {site.name}");
            else if (u.type == "attacked") Said($"{site.name} was attacked and held");
        }

        public Server.Site Site(long id) => Area?.sites.FirstOrDefault(s => s.id == id);
        public Server.Team Team(string id) => string.IsNullOrEmpty(id) ? null : Area?.teams.FirstOrDefault(t => t.id == id);
        public Server.Crate CrateAt(long site) => Area?.crates.FirstOrDefault(c => c.site == site && !c.claimed && c.left > 0);
        public bool Mine(Server.Site s) => !string.IsNullOrEmpty(s.owner) && s.owner == Me?.team;
        public bool Open => Area is { open: true, closed: false };

        /// The nearest crate the player can open from here.
        public Server.Crate CrateInReach() => !Open ? null : Area.crates.Where(c => !c.claimed && c.left > 0 && Distance(c.lat, c.lng) <= Area.reach)
            .OrderBy(c => Distance(c.lat, c.lng)).FirstOrDefault();

        /// Where the player is, if known yet.
        public bool Where(out LatitudeLongitude here)
        {
            here = default;
            if (Map.InitializationStatus < InitializationStatus.ReadyForUpdates) return false;
            if (ByHand) here = Map.MapboxMap.MapInformation.ConvertPositionToLatLng(Player.position);
            else if (Location.DefaultLocationProvider is { HasReceivedFirstFix: true } gps) here = gps.CurrentLocation.LatitudeLongitude;
            else return false;
            return true;
        }

        /// Meters from the player, the way the server measures.
        public float Distance(double lat, double lng) => Where(out var here) ? Meters(here.Latitude, here.Longitude, lat, lng) : float.MaxValue;

        static float Meters(double lat1, double lng1, double lat2, double lng2)
        {
            const double rad = Math.PI / 180;
            double x = (lng2 - lng1) * rad * Math.Cos((lat1 + lat2) / 2 * rad), y = (lat2 - lat1) * rad;
            return (float)(Math.Sqrt(x * x + y * y) * 6371000);
        }

        public void Select(long site)
        {
            Selected = Site(site);
            Changed();
        }

        public Awaitable SignIn(string name) => Try(async () => { await Server.SignIn(name); });
        public Awaitable CreateTeam(string name) => Try(async () => { await Server.CreateTeam(name); });
        public Awaitable JoinTeam(string code) => Try(async () => { await Server.JoinTeam(code.Trim().ToUpperInvariant()); });

        public Awaitable Do(string kind, long site, int troops, long crate = 0) => Try(async () =>
        {
            Where(out var here);
            var r = await Server.Act(new() { kind = kind, site = site, troops = troops, crate = crate, lat = here.Latitude, lng = here.Longitude });
            var name = Site(site)?.name;
            Said(r.@event switch
            {
                "crate_claimed" => $"You found {r.troops} troops",
                "captured" => $"You took {name}! {r.garrison} troops hold it",
                "repelled" => $"Not enough. {name} held on with {r.garrison}",
                "deposited" => $"{r.garrison} troops now hold {name}",
                "collected" => $"You're carrying {r.carrying} troops",
                _ => "Done",
            });
        });

        /// Runs something the player asked for, then looks at the result.
        async Awaitable Try(Func<Awaitable> act)
        {
            if (Busy) return;
            Busy = true;
            Changed();
            try { await act(); }
            catch (Server.Trouble t)
            {
                if (this != null) Said(t.Message);
            }
            if (this == null) return;
            Busy = false;
            if (Server.SignedIn) await Look();
            else Changed();
        }

        public bool CanWalk => Visiting || Joystick;

        /// Sends the player's piece on a walk to a landmark, for practice.
        public void WalkTo(Server.Site s)
        {
            if (!CanWalk) return;
            if (!ByHand) Follow(false);
            walkingTo = new LatitudeLongitude(s.lat, s.lng);
        }

        public void ToggleJoystick()
        {
            Joystick = !Joystick;
            PlayerPrefs.SetInt(StickKey, Joystick ? 1 : 0);
            Changed();
        }

        /// Stops or starts following GPS.
        void Follow(bool gps)
        {
            ByHand = !gps;
            walkingTo = null;
            Location.GetComponent<SnapTransformToLocationProvider>().enabled = gps;
            if (gps && Where(out var here)) Player.position = Map.MapboxMap.MapInformation.ConvertLatLngToPosition(here);
            stale = true;
            Changed();
        }

        /// Where the player may not walk, if anywhere.
        public Func<Vector3, bool> Blocked;

        /// Map units in a meter: Web Mercator stretches away from the equator.
        public float Stretch => 1 / (Mathf.Cos((float)Map.MapboxMap.MapInformation.LatitudeLongitude.Latitude * Mathf.Deg2Rad) * Map.MapboxMap.MapInformation.Scale);

        public void FollowGps() => Follow(true);

        /// Moves the player, up to 1 for full speed.
        public float Stride = 28; // meters a second, by joystick
        public void Steer(Vector3 way)
        {
            if (!Joystick || way == Vector3.zero || !Where(out _)) return;
            if (!ByHand) Follow(false);
            walkingTo = null;
            way *= Stride * Time.deltaTime * (PracticeRound.On ? Stretch : 1);
            // Slides along whatever is in the way.
            foreach (var step in new[] { way, new Vector3(way.x, 0, 0), new Vector3(0, 0, way.z) })
            {
                if (Blocked != null && Blocked(Player.position + step)) continue;
                Player.position += step;
                break;
            }
        }

        void Update()
        {
            if (walkingTo is { } to)
            {
                var at = Map.MapboxMap.MapInformation.ConvertLatLngToPosition(to);
                var way = Vector3.ProjectOnPlane(at - Player.position, Vector3.up);
                // Stops just short, so as not to stand inside the landmark.
                var left = way.magnitude - 34;
                if (left <= .1f) walkingTo = null;
                else Player.position += way.normalized * Mathf.Min(left, Time.deltaTime * Mathf.Clamp(way.magnitude * .8f, 30, 260));
            }
            // The map only notices movement when it recenters.
            if (Map.InitializationStatus >= InitializationStatus.ReadyForUpdates && (Player.position - drawnAt).sqrMagnitude > 60 * 60)
            {
                drawnAt = Player.position;
                Map.MapboxMap.ForceRedraw();
            }
            // Look again after moving a little, so new things come into reach.
            if (At == Stage.Playing && Looked && !Busy && Distance(seenLat, seenLng) is > 12 and < float.MaxValue && walkingTo == null)
            {
                if (Where(out var here)) (seenLat, seenLng) = (here.Latitude, here.Longitude);
                stale = true;
            }
        }

        void OnApplicationPause(bool paused) => stale = !paused;

        public void SwitchPlace()
        {
            PlayerPrefs.SetInt(VisitKey, Visiting ? 0 : 1);
            Reload();
        }

        public void SignOut()
        {
            Server.SignOut();
            Reload();
        }

        public static void Reload() => SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
    }
}
