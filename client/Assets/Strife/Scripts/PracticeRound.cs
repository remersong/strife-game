using System;
using System.Collections.Generic;
using System.Linq;
using Mapbox.BaseModule.Data.Vector2d;
using Mapbox.BaseModule.Map;
using Mapbox.LocationModule.Helpers;
using Strife.Practice;
using Strife.World;
using UnityEngine;
using UnityEngine.UI;

namespace Strife
{
    /// A practice battle, two against two with computers in the other places. It
    /// lasts half a day and goes on while the app is closed. Runs on the phone
    /// alone, walked with the joystick. The rules are in Battle, and the interface
    /// in PracticeHud.
    public partial class PracticeRound : MonoBehaviour
    {
        [Serializable] class File { public Shape[] blocks; }
        [Serializable] class Shape { public string name; public bool city; public double lat, lng; public double[] ring; public int[] next; }

        /// Whether the scene should open as a practice battle.
        public static bool On { get; private set; } = true;
        public static void Begin() => Open(true);
        /// Opens the first scene as the open-world version.
        public static void StartWithout() => On = false;
        /// Opens the first scene as a battle.
        public static void StartWith()
        {
            On = true;
            Chosen = Mode.Computers;
        }
        static void Open(bool on)
        {
            On = on;
            Game.Reload();
        }

        public Game Game;
        public Pawn Pawn;
        public ShiftMapForDistance Recenter;
        public OrbitCamera Orbit;
        public Transform Canvas;
        public TextAsset Blocks;
        public Material Piece, Ring;
        public Font Bold, Clean, Medium;

        const int Me = 0;
        static string[] Names = { "your team", "the Gondoliers" };
        static string Title(int team) => char.ToUpper(Names[team][0]) + Names[team].Substring(1);
        static Color32[] Colors = { AreaMap.Teams[3], AreaMap.Teams[0] };
        static readonly Color32 Bare = new(255, 255, 255, 255);

        class Mark
        {
            public Transform at, tag;
            public MeshFilter shape;
            public TextMesh words;
            public TextMesh[] edge; // the same number behind it, in the color of whose troops they are
            public Color32 color, worn;
            public string said, stands;
            public SpriteRenderer goods, pawn, pawnEdge;
            public Transform site, good; // what it makes, standing on its land
            public Transform works, wall, barrel, sails, shot; // what is built here
            public float rodeAt = -99;
            public readonly List<(Transform cart, Vector3 way)> carts = new();
            public readonly Vector3[] plots = { new(22, 0, -15), new(-22, 0, 14) }; // where buildings go
        }

        SpriteRenderer you; // from above, where the player is

        void OnDestroy() => TileView.InPlay = null;

        /// Everybody else: a computer's mind, and the figure it is seen as.
        class Other { public Rival mind; public Battle.Commander who; public Transform at; public Pawn pawn; }

        /// A battle as it is kept on the phone, and when that was.
        [Serializable] class Kept { public long at; public Battle.State state; public Rival.Mind[] minds; }
        static string KeptAt => System.IO.Path.Combine(Application.persistentDataPath, "practice.json");

        const float Stroll = 4; // meters a second with the joystick: unhurried, but not a real walk
        const float Step = .05f, Fine = .01f; // of battle, for each tick; fine is half a second


        public Battle Battle { get; private set; }
        public bool Playing { get; private set; }
        public float Speed = 1; // for tests
        public Rival Autopilot; // for tests
        public bool Alone; // for tests: everybody else waits

        Shape[] shapes;
        Mark[] marks;
        readonly List<Other> others = new();
        DateTime clockAt; // up to when time has been counted
        double owed; // battle still to be played, after being away for example
        bool away; // catching up with more than a moment
        int gained, lost; // tiles, while away
        Territory land;
        readonly List<(Transform on, Mesh mesh)> made = new();
        readonly LineRenderer[] lines = new LineRenderer[2];
        int chosen = -1; // the tile a menu is about
        int placing = -1; // the building being placed
        List<int> route; // a rail being planned
        Color32[] painted;
        Transform root;
        float stretch = 1;
        double midLat, midLng;

        void Awake()
        {
            if (!On)
            {
                enabled = false;
                return;
            }
            (Flat.Bold, Flat.Medium) = (Clean, Medium);
            Sides();
            shapes = JsonUtility.FromJson<File>(Blocks.text).blocks;
            (midLat, midLng) = (shapes.Average(s => s.lat), shapes.Average(s => s.lng));
            Interface();
            Recenter.OnRecentered += _ => Place();
        }

        // ---- setting up

        void Prepare(Battle.State online = null)
        {
            const double rad = Math.PI / 180;
            var random = new System.Random();
            var blocks = shapes.Select((s, i) => new Battle.Block
            {
                Id = i, Name = string.IsNullOrEmpty(s.name) ? null : s.name, City = s.city, Next = s.next,
                X = (float)((s.lng - midLng) * 111320 * Math.Cos(midLat * rad)), Y = (float)((s.lat - midLat) * 110574),
            }).ToArray();
            var kept = Online ? null : Recall(blocks.Length);
            Battle = online != null ? new Battle(Battle.Rules.Lasting(picking || view.hours == 0 ? 12 : view.hours), blocks, online) : kept != null ? new Battle(Battle.Rules.HalfDay(), blocks, kept.state) : new Battle(Battle.Rules.HalfDay(), blocks, 2, 2, random);
            Battle.Happened += Tell;
            Battle.Told = Online;
            land = new Territory(Array.ConvertAll(shapes, s => Enumerable.Range(0, s.ring.Length / 2).Select(i => (s.ring[i * 2], s.ring[i * 2 + 1])).ToArray()), 1280);
            TileView.InPlay = at => land.At(at) >= 0;
            root = new GameObject("Battle").transform;
            root.SetParent(Game.Map.UnityContext.MapRoot, false);
            Mesh[] plates = new Mesh[4], goods = new Mesh[4];
            marks = blocks.Select(b =>
            {
                var m = new Mark { at = new GameObject("Block", typeof(MeshRenderer)).transform, tag = new GameObject("Tag").transform };
                m.at.SetParent(root, false);
                m.at.localRotation = Quaternion.Euler(0, 25, 0);
                m.shape = m.at.gameObject.AddComponent<MeshFilter>();
                m.at.GetComponent<MeshRenderer>().sharedMaterial = Piece;
                m.tag.SetParent(root, false);
                var order = b.Landmark || b.Home >= 0 ? 7 : 2;
                m.edge = new[] { (-1, -1), (-1, 1), (1, -1), (1, 1) }.Select(o => Write(m.tag, Bare, new Vector3(o.Item1, o.Item2) * .42f, order)).ToArray();
                m.words = Write(m.tag, Bare, Vector3.zero, order + 2);
                SpriteRenderer Half(Pieces.Kind kind, int above)
                {
                    var half = new GameObject("Pawn").AddComponent<SpriteRenderer>();
                    half.transform.SetParent(m.tag, false);
                    half.transform.localScale = Vector3.one * 10;
                    (half.sprite, half.sortingOrder) = (Pieces.Get(kind), order + above);
                    return half;
                }
                (m.pawnEdge, m.pawn) = (Half(Pieces.Kind.TroopEdge, 0), Half(Pieces.Kind.Troop, 1));
                SpriteRenderer Icon()
                {
                    var icon = new GameObject("Icon").AddComponent<SpriteRenderer>();
                    icon.transform.SetParent(root, false);
                    icon.enabled = false;
                    return icon;
                }
                m.goods = Icon();
                if (b.Makes < 0) return m;
                m.goods.sprite = Pieces.Get(Pieces.Goods(b.Makes));
                m.site = new GameObject("Site").transform;
                m.site.SetParent(root, false);
                Stand(plates[b.Makes] ??= Models.Plate(Models.Goods[b.Makes]), m.site, Vector3.zero);
                m.good = Stand(goods[b.Makes] ??= Models.Good(b.Makes), m.site, Vector3.up * 15);
                return m;
            }).ToArray();
            var tempers = new[]
            {
                new Rival.Temper(), // your teammate
                new Rival.Temper { Cutting = 1.5f, Mortars = 1.5f }, // surrounds, and breaks things open
                new Rival.Temper { City = 1.3f, Walls = 1.6f, Houses = 1.4f }, // goes for the city, and digs in
            };
            for (var i = 1; i < Battle.Commanders.Length; i++)
            {
                // They look in about every fifty minutes, as a busy person might.
                var other = new Other { mind = Online ? null : new Rival(Battle, i, tempers[i - 1], random) { Every = 60, For = 8 }, who = Battle.Commanders[i], at = new GameObject("Somebody walks").transform };
                if (kept?.minds?.Length == 3) other.mind.Load(kept.minds[i - 1]);
                other.at.SetParent(root, false);
                var figure = new GameObject("Somebody");
                figure.SetActive(false);
                other.pawn = figure.AddComponent<Pawn>();
                (other.pawn.Follow, other.pawn.Recenter, other.pawn.Material, other.pawn.RingMaterial, other.pawn.Quick) = (other.at, Recenter, Piece, Ring, true);
                figure.SetActive(true);
                other.pawn.Paint(Colors[other.who.Team]);
                figure.SetActive(false);
                others.Add(other);
            }
            Game.Stride = Stroll;
            (Orbit.Roams, Orbit.Thumb) = (true, stick);
            you = new GameObject("You").AddComponent<SpriteRenderer>();
            you.transform.SetParent(root, false);
            you.sprite = Pieces.Get(Pieces.Kind.Mine);
            Pawn.Paint(Colors[Me]);
            Pawn.Quick = !Online;
            Place();
            var mine = Battle.Commanders[Me];
            Game.Player.position = kept != null ? root.TransformPoint(Spot(mine.X, mine.Y)) : marks[mine.At].at.position + new Vector3(0, 0, -12);
            Game.Blocked = p =>
            {
                var at = land.At(p);
                if (at < 0) return true;
                if (at == Battle.Commanders[Me].At || !Battle.Walled(Battle.Blocks[at], Me)) return false;
                Say("Walls. Only a mortar breaks them");
                return true;
            };
            for (var i = 0; i < 2; i++)
            {
                var line = new GameObject("Outline").AddComponent<LineRenderer>();
                (line.sharedMaterial, line.loop, line.numCornerVertices, line.shadowCastingMode) = (marks[0].goods.sharedMaterial, i != 1, 3, UnityEngine.Rendering.ShadowCastingMode.Off);
                line.startColor = line.endColor = new Color32(255, 222, 104, 255);
                lines[i] = line;
            }
            Orbit.Tapped = at => Tap(at);
            if (Online)
            {
                Game.Blocked = null;
                return;
            }
            if (kept == null)
            {
                ShowIntro();
                return;
            }
            clockAt = DateTimeOffset.FromUnixTimeMilliseconds(kept.at).UtcDateTime;
            Play();
        }

        Kept Recall(int blocks)
        {
            try
            {
                if (!System.IO.File.Exists(KeptAt)) return null;
                var kept = JsonUtility.FromJson<Kept>(System.IO.File.ReadAllText(KeptAt));
                if (kept?.state?.tiles?.Length == blocks && kept.state.rules == Battle.Version && kept.state.people.Length == 4) return kept;
            }
            catch (Exception e) when (e is ArgumentException or System.IO.IOException) { Debug.LogWarning("The kept battle can't be read: " + e.Message); }
            return null;
        }

        void Keep()
        {
            if (Online || Battle == null || !Playing && !ended || !Started) return;
            var here = Game.Map.MapboxMap.MapInformation.ConvertPositionToLatLng(Game.Player.position);
            var me = Battle.Commanders[Me];
            (me.X, me.Y) = ((float)((here.Longitude - midLng) * 111320 * Math.Cos(midLat * Math.PI / 180)), (float)((here.Latitude - midLat) * 110574));
            // Time already owed still has to be played.
            var at = clockAt.AddSeconds(-owed * Battle.R.Pace);
            var text = JsonUtility.ToJson(new Kept { at = new DateTimeOffset(at, TimeSpan.Zero).ToUnixTimeMilliseconds(), state = Battle.Save(), minds = others.Select(o => o.mind.Save()).ToArray() });
            // Written aside first, so that being cut short never spoils the last one.
            System.IO.File.WriteAllText(KeptAt + ".new", text);
            if (System.IO.File.Exists(KeptAt)) System.IO.File.Delete(KeptAt);
            System.IO.File.Move(KeptAt + ".new", KeptAt);
        }

        static void Forget() => System.IO.File.Delete(KeptAt);

        bool Started => clockAt != default;

        void OnApplicationPause(bool paused) { if (paused) Keep(); }
        void OnApplicationQuit() => Keep();

        /// Plays the battle up to now, a little each frame if there is much of it.
        void Advance()
        {
            var now = DateTime.UtcNow;
            owed += Math.Max(0, (now - clockAt).TotalSeconds) * Speed / Battle.R.Pace;
            clockAt = now;
            if (owed > 3 && Speed == 1 && !away) (away, gained, lost) = (true, 0, 0);
            var work = System.Diagnostics.Stopwatch.StartNew();
            // Big steps to catch up, small ones to watch a fight.
            var step = owed > 1 || Speed > 1 ? Step : Fine;
            while (owed >= step && !Battle.Over && work.ElapsedMilliseconds < 12)
            {
                owed -= step;
                Autopilot?.Tick(step);
                if (!Alone) foreach (var o in others) o.mind.Tick(step);
                Battle.Tick(step);
            }
            if (Battle.Over) owed = 0;
            if (!away || owed >= Step) return;
            away = false;
            if (gained + lost > 0) Say($"While you were away: {gained} taken, {lost} lost");
        }

        TextMesh Write(Transform on, Color32 color, Vector3 offset, int order)
        {
            var text = new GameObject("Words", typeof(MeshRenderer)).AddComponent<TextMesh>();
            text.transform.SetParent(on, false);
            text.transform.localPosition = offset;
            var drawn = text.GetComponent<MeshRenderer>();
            (drawn.sharedMaterial, drawn.sortingOrder) = (Clean.material, order);
            (text.font, text.fontSize, text.anchor, text.alignment, text.color) = (Clean, 72, TextAnchor.LowerCenter, TextAlignment.Center, color);
            return text;
        }

        Vector3 Spot(float x, float y) => Game.Map.MapboxMap.MapInformation.ConvertLatLngToPosition(
            new LatitudeLongitude(midLat + y / 110574, midLng + x / (111320 * Math.Cos(midLat * Math.PI / 180))));

        void Place()
        {
            if (land == null) return;
            stretch = Game.Stretch;
            land.Place(Game.Map.MapboxMap.MapInformation);
            for (var i = 0; i < marks.Length; i++)
            {
                marks[i].at.localPosition = Spot(Battle.Blocks[i].X, Battle.Blocks[i].Y);
                if (marks[i].site != null) (marks[i].site.localPosition, marks[i].site.localScale) = (marks[i].at.localPosition, Vector3.one * .66f * stretch);
                if (marks[i].works != null) (marks[i].works.localPosition, marks[i].works.localScale) = (marks[i].at.localPosition, Vector3.one * stretch);
            }
            Clear();
        }

        /// Finds two open spots in a block, clear of water, large buildings and the border.
        void Survey(int i)
        {
            var m = marks[i];
            var found = 0;
            foreach (var reach in new[] { 25f, 34, 43, 18, 52 })
                for (var turn = 0; turn < 12 && found < 2; turn++)
                {
                    var at = Quaternion.Euler(0, 30 + turn * 30, 0) * Vector3.forward * reach;
                    if (found == 1 && (m.plots[0] - at).magnitude < 26) continue;
                    var open = true;
                    for (var k = 0; k < 9 && open; k++)
                    {
                        var p = m.at.position + (at + (k == 8 ? Vector3.zero : Quaternion.Euler(0, k * 45, 0) * Vector3.forward * 11)) * stretch;
                        open = land.At(p) == i && !TileView.Solid(p);
                    }
                    if (open) m.plots[found++] = at;
                }
        }

        /// Keeps trees and houses off what stands on the blocks.
        void Clear()
        {
            if (Style.Board) TileView.KeepClear(marks.Select(m => m.at.position).Concat(marks.Where(m => m.works != null).SelectMany(m => m.plots.Select(p => m.at.position + p * stretch))), 14);
        }

        Transform Stand(Mesh mesh, Transform on, Vector3 at, string name = "Work")
        {
            var t = new GameObject(name, typeof(MeshRenderer)).transform;
            t.SetParent(on, false);
            t.localPosition = at;
            t.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            t.GetComponent<MeshRenderer>().sharedMaterial = Piece;
            made.Add((on, mesh));
            return t;
        }

        /// Puts up what a block now holds, if that changed.
        void Raise(int i)
        {
            var (m, b) = (marks[i], Battle.Blocks[i]);
            var stands = b.Owner < 0 ? "" : $"{b.Owner} {string.Join(" ", b.Built)} {string.Join(" ", b.Better)} {string.Join(",", b.Rails)}";
            if (b.Owner >= 0 && b.Built.Count == 0 && b.Rails.Count == 0) stands = "";
            if (stands == (m.stands ?? "")) return;
            m.stands = stands;
            if (m.works != null)
            {
                foreach (var old in made.Where(x => x.on == m.works)) Destroy(old.mesh);
                made.RemoveAll(x => x.on == m.works);
                Destroy(m.works.gameObject);
            }
            (m.works, m.wall, m.barrel, m.sails, m.shot) = (null, null, null, null, null);
            m.carts.Clear();
            if (stands != "")
            {
                m.works = new GameObject("Works").transform;
                m.works.SetParent(root, false);
                (m.works.localPosition, m.works.localScale) = (m.at.localPosition, Vector3.one * stretch);
                var team = Color32.Lerp(Colors[b.Owner], new Color32(255, 244, 236, 255), .3f);
                Survey(i);
                var plot = 0;
                foreach (var kind in b.Built)
                {
                    if (kind == Battle.Kind.Walls)
                    {
                        var (s, kx) = (shapes[i], 111320 * Math.Cos(midLat * Math.PI / 180));
                        m.wall = Stand(Models.Rampart(Enumerable.Range(0, s.ring.Length / 2).Select(k => new Vector2((float)((s.ring[k * 2 + 1] - s.lng) * kx), (float)((s.ring[k * 2] - s.lat) * 110574))).ToArray(), team), m.works, Vector3.zero);
                        continue;
                    }
                    var at = m.plots[plot++];
                    var name = b.Better.Contains(kind) ? "Better" : "Work"; // those are bigger
                    if (kind == Battle.Kind.House) Stand(Models.Barracks(team), m.works, at, name).localRotation = Quaternion.Euler(0, 35 + plot * 80, 0);
                    else if (kind == Battle.Kind.Mill)
                    {
                        var mill = Stand(Models.Windmill(team), m.works, at, name);
                        mill.localRotation = Quaternion.Euler(0, 200, 0);
                        m.sails = Stand(Models.Sails(), mill, new(0, 14.5f, 6));
                        made.Add((m.works, m.sails.GetComponent<MeshFilter>().sharedMesh));
                    }
                    else
                    {
                        var stand = Stand(Models.MortarBase(), m.works, at, name);
                        m.barrel = Stand(Models.MortarBarrel(), stand, new(0, 5, 0));
                        m.shot = Stand(Models.Shot(), m.works, at);
                        m.shot.gameObject.SetActive(false);
                    }
                }
                // Each stretch of track belongs to the lower-numbered end.
                foreach (var n in b.Rails.Where(n => n > i))
                {
                    var way = new Vector3(Battle.Blocks[n].X - b.X, 0, Battle.Blocks[n].Y - b.Y);
                    Stand(Models.Track(way), m.works, Vector3.zero, "Track");
                    var cart = Stand(Models.Railcar(team), m.works, way * .5f, "Cart");
                    cart.localRotation = Quaternion.LookRotation(way);
                    m.carts.Add((cart, way));
                }
            }
            Clear();
        }

        /// Turns the sails, runs the cars and fires the mortars.
        void Work(int i)
        {
            var (m, b) = (marks[i], Battle.Blocks[i]);
            if (m.works == null) return;
            var now = Time.time;
            if (m.wall != null) m.wall.localScale = new(1, Mathf.Lerp(.25f, 1, b.Walls / Battle.Stands(b)) * (b.Better.Contains(Battle.Kind.Walls) ? 1.5f : 1), 1);
            if (m.sails != null) m.sails.localRotation = Quaternion.Euler(0, 0, now * 50);
            // The cars only run when troops were just sent.
            var ride = (Time.time - m.rodeAt) / 3;
            foreach (var (cart, track) in m.carts) cart.localPosition = track * (ride < 1 ? Mathf.Repeat(.5f + ride * 2, 1) : .5f);
            if (m.barrel == null) return;
            var firing = b.Aim >= 0;
            var t = Mathf.Repeat(now / 2.2f, 1);
            if (m.shot.gameObject.activeSelf != (firing && t < .6f)) m.shot.gameObject.SetActive(firing && t < .6f);
            if (!firing) return;
            var aim = Battle.Blocks[b.Aim];
            var way = new Vector3(aim.X - b.X, 0, aim.Y - b.Y);
            m.barrel.parent.localRotation = Quaternion.LookRotation(way);
            m.barrel.localRotation = Quaternion.Euler(38, 0, 0);
            m.barrel.localScale = new(1, t < .1f ? .82f : 1, 1);
            var u = t / .6f;
            m.shot.localPosition = m.barrel.parent.localPosition + way * (u * .9f) + Vector3.up * (8 + 4 * way.magnitude * .45f * u * (1 - u));
        }

        /// Lets the computer play the player's side, for tests.
        public void PlayItself()
        {
            Autopilot = new Rival(Battle, Me, new(), new System.Random(1));
            Play();
        }

        public Vector3 MiddleOf(int block) => marks[block].at.position;

        // ---- playing

        float keepAt;
        bool menuUp;

        void Update()
        {
            Fit();
            if (Battle == null)
            {
                if (Game.Map.InitializationStatus < InitializationStatus.ReadyForUpdates || menuUp) return;
                if (Chosen == Mode.Computers) Prepare();
                else
                {
                    if (Chosen == Mode.Menu)
                    {
                        menuUp = true;
                        ShowMenu();
                    }
                    else if (Matches.In) _ = Talk();
                    else if (!lobby) ShowDoor();
                    return;
                }
            }
            Battle.Commanders[Me].ByHand = Autopilot == null;
            // The battle does not wait for anyone, but nobody walks while reading.
            if (Playing)
            {
                if (away || Reading && Autopilot == null) { }
                else if (Autopilot != null) Game.Player.position = Spot(Autopilot.X, Autopilot.Y);
                else if (Online) Locate();
                else Game.Steer(Quaternion.Euler(0, Horizon.Camera.transform.eulerAngles.y, 0) * new Vector3(stick.Push.x, 0, stick.Push.y));
                var at = land.At(Game.Player.position);
                if (!Online && Autopilot == null && at >= 0 && at != Battle.Commanders[Me].At && !Battle.Walled(Battle.Blocks[at], Me)) Battle.Enter(Me, at);
                if (!Online) Advance();
                if (Time.unscaledTime > keepAt)
                {
                    keepAt = Time.unscaledTime + 20;
                    Keep();
                }
                if (Battle.Over && !ended) End();
            }
            foreach (var o in others)
            {
                // Online nobody is told where on the tile someone is, so they stand in a row.
                if (!Online) o.at.localPosition = Spot(o.who.X, o.who.Y);
                else if (o.who.At >= 0) o.at.localPosition = Spot(Battle.Blocks[o.who.At].X - 20 + others.IndexOf(o) * 7, Battle.Blocks[o.who.At].Y - 12);
                // Nobody is shown on the map, except face to face.
                var near = o.who.At == Battle.Commanders[Me].At && (o.who.Army > 0 || o.who.Team == Me);
                if (o.pawn.gameObject.activeSelf == near) continue;
                if (near) o.pawn.transform.position = o.at.position;
                o.pawn.gameObject.SetActive(near);
            }
            Paint();
            for (var i = 0; i < marks.Length; i++)
            {
                Raise(i);
                Work(i);
            }
            Figures();
        }

        Color32 ColorOf(Battle.Block b)
        {
            if (b.Owner < 0) return Bare;
            // Land cut off from home fades.
            return b.Linked ? Colors[b.Owner] : Color32.Lerp(Colors[b.Owner], new Color32(178, 178, 172, 255), .42f);
        }

        void Paint()
        {
            var colors = Array.ConvertAll(Battle.Blocks, b =>
            {
                var c = ColorOf(b);
                if (b.Owner < 0) c.a = 0;
                return c;
            });
            if (painted != null && colors.SequenceEqual(painted)) return;
            for (var i = 0; i < marks.Length; i++)
            {
                if (painted != null && colors[i].Equals(painted[i])) continue;
                var b = Battle.Blocks[i];
                marks[i].color = ColorOf(b);
                // Only landmarks and homes stand out. Land shows whose it is by its color.
                marks[i].shape.sharedMesh = b.Landmark || b.Home >= 0 ? Models.Marker(true, marks[i].color) : null;
            }
            land.Paint(painted = colors);
        }

        bool Touches(Battle.Block b, Func<Battle.Block, bool> which) => b.Next.Any(n => which(Battle.Blocks[n]));

        /// The tiles the player could walk to next, as far as they are in view ahead.
        bool Ahead(Battle.Block b)
        {
            if (!b.Next.Contains(Battle.Commanders[Me].At)) return false;
            var cam = Horizon.Camera;
            var at = cam.WorldToViewportPoint(Horizon.Bend(marks[b.Id].at.position));
            return at.z > 0 && at.x is > .04f and < .96f && Vector3.Dot(cam.transform.forward, marks[b.Id].at.position - Pawn.transform.position) > 0;
        }

        /// How many troops stand there, rounded up if they have to be beaten.
        static string Count(Battle.Block b) => (b.Owner == Me ? Mathf.FloorToInt(b.Troops) : Mathf.CeilToInt(b.Troops)).ToString();
        static Color32 TroopsColor(Battle.Block b) => b.Owner >= 0 ? Colors[b.Owner] : Flat.Green;

        void LateUpdate()
        {
            var cam = Horizon.Camera;
            if (cam == null || marks == null) return;
            var above = Horizon.Overview;
            var high = above > .5f;
            var grow = 1 + above * Mathf.Clamp(Horizon.Distance / 2600, 0, 1.6f);
            for (var i = 0; i < marks.Length; i++)
            {
                var (m, b) = (marks[i], Battle.Blocks[i]);
                var big = b.Landmark || b.Home >= 0;
                var since = Battle.Since(b.ChangedAt);
                var fighting = Battle.Since(b.FoughtAt) < 3;
                var lively = 1 + .5f * Mathf.Exp(-3 * since) * Mathf.Cos(since * 11) + (fighting ? .12f * Mathf.Sin(Time.time * 22) : 0);
                m.at.localScale = Vector3.one * grow * (b.Landmark ? .62f + .5f * above : big ? .56f + .44f * above : .42f + .2f * above) * stretch * lively;
                if (m.site != null)
                {
                    if (m.site.gameObject.activeSelf == high) m.site.gameObject.SetActive(!high);
                    if (!high)
                    {
                        m.good.localPosition = Vector3.up * (15 + 1.2f * Mathf.Sin(Time.time * 1.6f + i));
                        m.good.localRotation = Quaternion.Euler(0, Time.time * 24 + i * 50, 0);
                    }
                }
                // Buildings can be told apart from above, too.
                if (m.works != null)
                    foreach (Transform work in m.works) if (work != m.wall && !work.name.StartsWith("Track")) work.localScale = Vector3.one * (1 + 1.3f * above) * (work.name == "Better" ? 1.35f : 1);

                // The troops on every tile that can be known about.
                var words = !picking && (high || Ahead(b)) && Battle.Sees(Me, b) ? Count(b) : "";
                var show = words != "";
                if (m.tag.gameObject.activeSelf != show) m.tag.gameObject.SetActive(show);
                m.goods.enabled = high && b.Makes >= 0;
                var fits = placing >= 0 && i != chosen && b.Owner == Me && b.Linked;
                if (show)
                {
                    if (words != m.said)
                    {
                        m.words.text = m.said = words;
                        foreach (var t in m.edge) t.text = words;
                        m.pawn.transform.localPosition = m.pawnEdge.transform.localPosition = new Vector3(-words.Length * 2.45f - 3.4f, 4.1f, 0);
                    }
                    var color = TroopsColor(b);
                    if (fighting) color = Color32.Lerp(color, Flat.Red, .5f + .5f * Mathf.Sin(Time.time * 9));
                    if (!color.Equals(m.worn))
                    {
                        m.worn = m.pawn.color = color;
                        foreach (var t in m.edge) t.color = color;
                    }
                    m.tag.position = Horizon.Bend(m.at.position) + Vector3.up * ((big ? 42 : m.shape.sharedMesh != null ? 44 : m.site != null && !high ? 34 : 10) * (m.shape.sharedMesh != null ? m.at.localScale.y : .5f) + 3 * grow);
                    m.tag.rotation = cam.transform.rotation;
                    var far = Vector3.Distance(cam.transform.position, m.tag.position);
                    m.tag.localScale = Vector3.one * (far * Mathf.Lerp(.0028f, .0016f, above));
                    if (high)
                    {
                        // Below whatever stands on the tile, and lifted towards the eye, or the board would cut through it.
                        var scale = m.tag.localScale.y;
                        m.tag.position = Horizon.Bend(m.at.position) + Vector3.up * 8 - cam.transform.up * scale * (m.goods.enabled || m.shape.sharedMesh != null ? 9.5f : 4);
                        m.tag.position += (cam.transform.position - m.tag.position).normalized * scale * 24;
                    }
                }
                if (!m.goods.enabled) continue;
                var on = Horizon.Bend(m.at.position) + Vector3.up * 8;
                var size = Vector3.Distance(cam.transform.position, on) * .021f;
                // Lifted towards the eye, or the board would cut through it.
                on += (cam.transform.position - on).normalized * size * 1.6f;
                Lay(m.goods, on + cam.transform.up * (show ? size * .62f : 0), size);
                m.goods.color = new Color(1, 1, 1, placing < 0 || fits ? 1 : .3f);
            }
            PlaceCrate(grow);
            Outline();
            you.enabled = above > .3f && !picking && (!Online || Present);
            if (you.enabled)
            {
                var spot = Horizon.Bend(Pawn.transform.position) + Vector3.up * 40;
                Lay(you, spot, Vector3.Distance(cam.transform.position, spot) * .034f);
                you.sortingOrder = 6;
            }

            void Lay(SpriteRenderer icon, Vector3 at, float size)
            {
                icon.transform.SetPositionAndRotation(at, cam.transform.rotation);
                icon.transform.localScale = Vector3.one * size;
            }
        }

        Transform crate; // troops that lie ready at a landmark

        void PlaceCrate(float grow)
        {
            var on = !picking && Battle.Drop >= 0;
            if (crate == null)
            {
                if (!on) return;
                crate = new GameObject("Crate", typeof(MeshFilter), typeof(MeshRenderer)).transform;
                crate.SetParent(root, false);
                crate.GetComponent<MeshFilter>().sharedMesh = Models.Crate();
                crate.GetComponent<MeshRenderer>().sharedMaterial = Piece;
            }
            if (crate.gameObject.activeSelf != on) crate.gameObject.SetActive(on);
            if (!on) return;
            // In front of the landmark, and the bigger the further away.
            crate.localPosition = marks[Battle.Drop].at.localPosition + Quaternion.Euler(0, 160, 0) * Vector3.forward * (14 + 10 * (grow - 1)) * stretch;
            crate.localScale = Vector3.one * stretch * 1.4f * (1 + 2.6f * (grow - 1)) * (1 + .04f * Mathf.Sin(Time.time * 3));
            crate.localRotation = Quaternion.Euler(0, 25, 0);
        }

        /// Draws around the chosen block, and along a planned rail.
        void Outline()
        {
            var width = 2.2f + Horizon.Distance * .0035f;
            Ring(lines[0], chosen);
            void Ring(LineRenderer line, int block)
            {
                line.enabled = block >= 0;
                if (block < 0) return;
                var ring = shapes[block].ring;
                line.positionCount = ring.Length / 2;
                line.widthMultiplier = width;
                for (var i = 0; i < ring.Length / 2; i++)
                    line.SetPosition(i, Horizon.Bend(root.TransformPoint(Game.Map.MapboxMap.MapInformation.ConvertLatLngToPosition(new LatitudeLongitude(ring[i * 2], ring[i * 2 + 1])))) + Vector3.up * 3);
            }
            lines[1].enabled = route != null;
            if (route == null) return;
            lines[1].positionCount = route.Count;
            lines[1].widthMultiplier = width * 1.6f;
            for (var i = 0; i < route.Count; i++) lines[1].SetPosition(i, Horizon.Bend(marks[route[i]].at.position) + Vector3.up * 5);
        }

        /// Which block a spot on the screen shows, or -1.
        int BlockAt(Vector2 screen)
        {
            var ray = Horizon.Camera.ScreenPointToRay(screen);
            var (at, height) = (Vector3.zero, 0f);
            for (var i = 0; i < 6; i++)
            {
                if (ray.direction.y > -.02f) return -1;
                at = ray.GetPoint((height - ray.origin.y) / ray.direction.y);
                height = Horizon.Bend(at).y - at.y;
                at.y = 0;
            }
            return land.At(at);
        }

        void Tell(Battle.News news, Battle.Block b, int by, int was)
        {
            if (away)
            {
                if (news is Battle.News.Took or Battle.News.Lost or Battle.News.Withered)
                {
                    if (by == Me) gained++;
                    if (was == Me) lost++;
                }
                return;
            }
            var name = b.Name ?? "a tile";
            if (news == Battle.News.Dropped) Say($"{Battle.R.DropTroops:0} troops were left at {name}");
            else if (news == Battle.News.Built)
            {
                if (by != Me && b.Landmark && b.Walls > 0 && b.Built[^1] == Battle.Kind.Walls) Say($"{Title(by)} walled {name}");
            }
            else if (news == Battle.News.Breached)
            {
                if (by == Me) Say(b.Landmark ? $"The walls at {name} are down!" : $"Your team broke {Names[was]}' walls");
                else if (was == Me) Say($"{Title(by)} broke your walls{(b.Landmark ? $" at {name}" : "")}");
            }
            else if (news == Battle.News.Beaten)
            {
                var mine = b.Id == Battle.Commanders[Me].At;
                if (was == Me) Say(mine && Battle.Commanders[Me].Army <= 0 ? "Your army was beaten" : "Your teammate's army was beaten");
                else if (by == Me && mine) Say($"You beat {Names[was]}");
            }
            else if (news == Battle.News.Withered)
            {
                if (was == Me) Say($"You lost {name}: it was cut off for too long");
                else if (b.Landmark) Say($"{Title(was)} lost {name}: it was cut off");
            }
            else if (was == Me && news == Battle.News.Lost) Say($"{Title(by)} took {name} from you{(b.Severed ? " and cut your rail" : "")}");
            else if (b.Landmark) Say($"{(by == Me ? "Your team" : Title(by))} took {name}{(by == Me ? "!" : "")}");
        }
    }
}
