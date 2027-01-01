using System;
using System.Collections.Generic;
using System.Linq;
using Mapbox.BaseModule.Data.Vector2d;
using Mapbox.BaseModule.Map;
using Mapbox.Example.Scripts.Map;
using Mapbox.LocationModule.Helpers;
using Strife.World;
using UnityEngine;

namespace Strife
{
    /// Puts an area's zones, landmarks and crates into the world, in the colors
    /// of the teams that hold them. Landmarks can be tapped.
    public class AreaMap : MonoBehaviour
    {
        [Serializable] public class File { public string name; public double lat, lng; public Server.Site[] sites; public Zone[] zones; }
        [Serializable] public class Zone { public string id; public Point[] points; }
        [Serializable] public class Point { public double lat, lon; }

        public MapboxMapBehaviour Map;
        public ShiftMapForDistance Recenter;
        public TextAsset AreaFile;
        public Material PieceMaterial, RingMaterial;
        public Font Font;
        public Game Game;

        /// Team colors, by the number the server gives each team.
        public static readonly Color32[] Teams =
        {
            new(206, 92, 78, 255), new(74, 134, 190, 255), new(232, 184, 88, 255), new(136, 104, 170, 255),
            new(60, 150, 142, 255), new(222, 132, 64, 255), new(214, 126, 156, 255), new(78, 88, 128, 255),
        };
        static readonly Color32 Bare = new(250, 244, 230, 255);

        class Piece
        {
            public Server.Site site;
            public Transform at;
            public MeshFilter shape;
            public Color32 color;
            public float changed = -9;
            public Transform tag, ring;
            public TextMesh words, under;
        }

        readonly List<Piece> pieces = new();
        readonly List<(Transform at, long id)> crates = new();
        File area;
        Territory territory;
        Transform root;
        Color32[] painted;
        Mesh crate, patch;
        float stretch = 1;

        void Awake()
        {
            if (PracticeRound.On) return; // it draws its own land
            area = JsonUtility.FromJson<File>(AreaFile.text);
            Map.Initialized += _ =>
            {
                territory = new Territory(Array.ConvertAll(area.zones, z => Array.ConvertAll(z.points, p => (p.lat, p.lon))));
                Draw();
            };
            Recenter.OnRecentered += _ => Draw();
            Game.Changed += Refresh;
        }

        Color32 ColorOf(Server.Site s) => Game.Team(s.owner) is { } t ? Teams[t.color % Teams.Length] : Bare;

        /// Matches the pieces to what the server last said.
        void Refresh()
        {
            if (territory == null || Game.Area == null) return;
            var sites = Game.Area.sites;
            if (sites.Length != pieces.Count || sites.Where((s, i) => s.id != pieces[i].site.id).Any()) Draw();
            for (var i = 0; i < sites.Length; i++)
            {
                var p = pieces[i];
                p.site = sites[i];
                Label(p);
                var color = ColorOf(p.site);
                if (color.Equals(p.color)) continue;
                (p.color, p.changed) = (color, Time.time);
                p.shape.sharedMesh = Models.Marker(p.site.city, color);
            }
            PaintLand();
            PlaceCrates();
        }

        /// Whoever holds a zone's city colors its land.
        void PaintLand()
        {
            var colors = Array.ConvertAll(area.zones, z =>
            {
                var city = pieces.Find(p => p.site.city && Inside(z.points, p.site));
                var c = city?.color ?? Bare;
                if (c.Equals(Bare)) c.a = 0;
                return c;
            });
            if (painted != null && colors.SequenceEqual(painted)) return;
            territory.Paint(painted = colors);
        }

        /// Starts over, as the map does when it recenters.
        void Draw()
        {
            var map = Map.MapboxMap.MapInformation;
            territory.Place(map);
            if (root != null) Destroy(root.gameObject);
            pieces.Clear();
            crates.Clear();
            root = new GameObject(area.name).transform;
            root.SetParent(Map.UnityContext.MapRoot, false);
            // The map uses Web Mercator, which stretches distances away from the equator.
            stretch = 1f / (Mathf.Cos((float)area.lat * Mathf.Deg2Rad) * map.Scale);
            foreach (var s in Game.Area?.sites ?? area.sites)
            {
                var p = new Piece { site = s, color = ColorOf(s), at = new GameObject(s.name, typeof(MeshFilter), typeof(MeshRenderer)).transform };
                p.at.SetParent(root, false);
                p.at.localPosition = map.ConvertLatLngToPosition(new LatitudeLongitude(s.lat, s.lng));
                p.at.localRotation = Quaternion.Euler(0, 25, 0);
                p.shape = p.at.GetComponent<MeshFilter>();
                p.shape.sharedMesh = Models.Marker(s.city, p.color);
                p.at.GetComponent<MeshRenderer>().sharedMaterial = PieceMaterial;
                p.ring = new GameObject("In reach", typeof(MeshFilter), typeof(MeshRenderer)).transform;
                p.ring.SetParent(root, false);
                p.ring.localPosition = p.at.localPosition + Vector3.up * .5f;
                p.ring.localScale = Vector3.one * (s.city ? 14 : 9) * stretch;
                p.ring.GetComponent<MeshFilter>().sharedMesh = patch ??= Models.Patch();
                p.ring.GetComponent<MeshRenderer>().sharedMaterial = RingMaterial;
                p.ring.gameObject.SetActive(false);
                p.tag = new GameObject("Tag").transform;
                p.tag.SetParent(root, false);
                p.under = Write(p.tag, new Color32(52, 40, 34, 200), new Vector3(.5f, -.5f, .5f));
                p.words = Write(p.tag, new Color32(255, 250, 238, 255), Vector3.zero);
                Label(p);
                pieces.Add(p);
            }
            PaintLand();
            PlaceCrates();
            if (Style.Board) TileView.KeepClear(pieces.ConvertAll(p => p.at.position), 15);
        }

        void PlaceCrates()
        {
            var open = Game.Area?.crates.Where(c => !c.claimed && c.left > 0).ToArray() ?? Array.Empty<Server.Crate>();
            if (open.Select(c => c.id).SequenceEqual(crates.Select(c => c.id))) return;
            foreach (var (at, _) in crates) Destroy(at.gameObject);
            crates.Clear();
            crate ??= Models.Crate();
            var count = new Dictionary<long, int>(); // how many are at each landmark so far
            foreach (var c in open)
            {
                var home = pieces.Find(p => p.site.id == c.site);
                if (home == null) continue;
                count.TryGetValue(c.site, out var n);
                count[c.site] = n + 1;
                var box = new GameObject("Crate", typeof(MeshFilter), typeof(MeshRenderer)).transform;
                box.SetParent(root, false);
                // Around the front of the landmark, turned a little each time.
                box.localPosition = home.at.localPosition + Quaternion.Euler(0, 150 + n * 55, 0) * Vector3.forward * (home.site.city ? 15 : 11) * stretch;
                box.localRotation = Quaternion.Euler(0, c.id * 47 % 360, 0);
                box.GetComponent<MeshFilter>().sharedMesh = crate;
                box.GetComponent<MeshRenderer>().sharedMaterial = PieceMaterial;
                crates.Add((box, c.id));
            }
        }

        TextMesh Write(Transform on, Color32 color, Vector3 offset)
        {
            var text = new GameObject("Words", typeof(MeshRenderer)).AddComponent<TextMesh>();
            text.transform.SetParent(on, false);
            text.transform.localPosition = offset;
            text.GetComponent<MeshRenderer>().sharedMaterial = Font.material;
            (text.font, text.fontSize, text.anchor, text.alignment, text.color) = (Font, 80, TextAnchor.LowerCenter, TextAlignment.Center, color);
            return text;
        }

        static void Label(Piece p) => p.words.text = p.under.text = p.site.troops < 0 ? p.site.name : $"{p.site.name}\n{p.site.troops}";

        static bool Inside(Point[] ring, Server.Site s)
        {
            var inside = false;
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
                if (ring[i].lat > s.lat != ring[j].lat > s.lat && s.lng < (ring[j].lon - ring[i].lon) * (s.lat - ring[i].lat) / (ring[j].lat - ring[i].lat) + ring[i].lon)
                    inside = !inside;
            return inside;
        }

        /// The landmark drawn nearest to a spot on the screen, or 0.
        public long Pick(Vector2 screen)
        {
            var cam = Horizon.Camera;
            long best = 0;
            var closest = Screen.width * .1f;
            foreach (var p in pieces)
            {
                var foot = Horizon.Bend(p.at.position);
                Vector3 a = cam.WorldToScreenPoint(foot), b = cam.WorldToScreenPoint(foot + Vector3.up * Height(p));
                if (a.z < 0) continue;
                var t = Mathf.Clamp01(Vector2.Dot(screen - (Vector2)a, b - a) / Mathf.Max(1, ((Vector2)(b - a)).sqrMagnitude));
                var d = Vector2.Distance(screen, Vector2.Lerp(a, b, t));
                if (d < closest) (closest, best) = (d, p.site.id);
            }
            return best;
        }

        static float Height(Piece p) => (p.site.city ? 42 : 14) * p.at.localScale.y;

        // The horizon bends in the shaders, but labels are plain text and must follow it here.
        void LateUpdate()
        {
            var cam = Horizon.Camera;
            if (cam == null) return;
            var above = Mathf.InverseLerp(.05f, .4f, Horizon.Overview);
            // From above, pieces grow so they can still be made out.
            var grow = 1 + Horizon.Overview * Mathf.Clamp(Horizon.Distance / 2600, 0, 1.6f);
            foreach (var p in pieces)
            {
                var chosen = Game.Selected?.id == p.site.id;
                // Landmarks light up once the player is close enough to act.
                var reach = Game.Area != null && Vector3.Distance(p.at.position, Game.Player.position) <= Game.Area.reach * stretch;
                if (p.ring.gameObject.activeSelf != reach) p.ring.gameObject.SetActive(reach);
                var since = Time.time - p.changed;
                // Bounces when it changes hands, and breathes while chosen.
                var lively = 1 + .5f * Mathf.Exp(-3 * since) * Mathf.Cos(since * 11) + (chosen ? .06f + .05f * Mathf.Sin(Time.time * 4) : 0);
                p.at.localScale = Vector3.one * grow * (p.site.city ? .72f + .6f * Horizon.Overview : 1.1f) * stretch * lively;

                // Names show nearby, and for cities also from above.
                var away = Vector3.Distance(p.at.position, Horizon.Center);
                var fade = Mathf.InverseLerp(420, 330, away) * (1 - above);
                if (p.site.city) fade = Mathf.Max(fade, above);
                if (chosen) fade = 1;
                if (p.tag.gameObject.activeSelf != fade > 0) p.tag.gameObject.SetActive(fade > 0);
                if (fade == 0) continue;
                p.tag.position = Horizon.Bend(p.at.position) + Vector3.up * (Height(p) + 5 * grow);
                p.tag.rotation = cam.transform.rotation;
                p.tag.localScale = Vector3.one * (Vector3.Distance(cam.transform.position, p.tag.position) * Mathf.Lerp(.0015f, .0021f, above));
                foreach (var t in new[] { p.words, p.under })
                {
                    var c = t.color;
                    c.a = t == p.words ? fade : fade * .8f;
                    t.color = c;
                }
            }
            foreach (var (box, id) in crates)
                // A small shake now and then, as if something inside wants out.
                (box.localScale, box.localRotation) = (Vector3.one * grow * (1.15f + 1.6f * Horizon.Overview) * stretch,
                    Quaternion.Euler(0, id * 47 % 360, Mathf.Max(0, Mathf.Sin(Time.time * 1.3f + id) - .85f) * 30 * Mathf.Sin(Time.time * 30)));
        }
    }
}
