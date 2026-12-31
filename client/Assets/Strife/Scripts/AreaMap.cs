using System;
using System.Collections.Generic;
using Mapbox.BaseModule.Data.Vector2d;
using Mapbox.BaseModule.Map;
using Mapbox.Example.Scripts.Map;
using Mapbox.LocationModule.Helpers;
using Strife.World;
using UnityEngine;

namespace Strife
{
    /// Puts an area's zones and landmarks into the world.
    public class AreaMap : MonoBehaviour
    {
        [Serializable] public class Area { public string name; public double lat, lng; public Site[] sites; public Zone[] zones; }
        [Serializable] public class Site { public string name; public bool city; public double lat, lng; }
        [Serializable] public class Zone { public string id; public Point[] points; }
        [Serializable] public class Point { public double lat, lon; }

        public MapboxMapBehaviour Map;
        public ShiftMapForDistance Recenter;
        public TextAsset AreaFile;
        public Material PieceMaterial;
        [Tooltip("Made-up owners, to see how held land looks before the server is connected.")] public bool Demo;

        static readonly Color32[] Teams = { new(206, 92, 78, 255), new(74, 134, 190, 255), new(232, 184, 88, 255) };
        static readonly Color32 Nobody = new(250, 244, 230, 0);

        readonly List<(Transform label, Vector3 at, TextMesh[] texts)> labels = new();
        readonly List<(Transform piece, Vector3 at)> pieces = new();
        float stretch = 1;
        Area area;
        Territory territory;
        Transform root;

        void Awake()
        {
            area = JsonUtility.FromJson<Area>(AreaFile.text);
            Map.Initialized += _ =>
            {
                territory = new Territory(Array.ConvertAll(area.zones, z => Array.ConvertAll(z.points, p => (p.lat, p.lon))));
                var colors = new Color32[area.zones.Length];
                for (var i = 0; i < colors.Length; i++) colors[i] = OwnerOf(i);
                territory.Paint(colors);
                Draw();
            };
            Recenter.OnRecentered += _ => Draw();
        }

        Color32 OwnerOf(int zone) => Demo && zone >= 0 && zone % 4 < 3 ? Teams[zone % 4] : Nobody;

        void Draw()
        {
            var map = Map.MapboxMap.MapInformation;
            territory.Place(map);
            if (root != null) Destroy(root.gameObject);
            labels.Clear();
            pieces.Clear();
            root = new GameObject(area.name).transform;
            root.SetParent(Map.UnityContext.MapRoot, false);
            // The map uses Web Mercator, which stretches distances away from the equator.
            stretch = 1f / (Mathf.Cos((float)area.lat * Mathf.Deg2Rad) * map.Scale);
            foreach (var s in area.sites)
            {
                var site = new GameObject((s.city ? "*" : "") + s.name, typeof(MeshFilter), typeof(MeshRenderer)).transform;
                site.SetParent(root, false);
                site.localPosition = map.ConvertLatLngToPosition(new LatitudeLongitude(s.lat, s.lng));
                site.localRotation = Quaternion.Euler(0, 25, 0);
                var owner = OwnerOf(Array.FindIndex(area.zones, z => Inside(z.points, s)));
                site.GetComponent<MeshFilter>().sharedMesh = Models.Marker(s.city, owner.a == 0 ? new Color32(250, 244, 230, 255) : owner);
                site.GetComponent<MeshRenderer>().sharedMaterial = PieceMaterial;

                pieces.Add((site, site.position));
                if (!s.city) continue;
                var label = new GameObject("Label").transform;
                label.SetParent(root, false);
                var text = Write(label, s.name, new Color32(255, 250, 238, 255), Vector3.zero);
                var under = Write(new GameObject("Shadow").transform, s.name, new Color32(52, 40, 34, 200), new Vector3(.5f, -.5f, .5f));
                under.transform.SetParent(label, false);
                labels.Add((label, site.position + Vector3.up * 66, new[] { text, under }));
            }
            if (Style.Board) TileView.KeepClear(pieces.ConvertAll(p => p.at), 15);
        }

        static TextMesh Write(Transform on, string words, Color32 color, Vector3 offset)
        {
            on.localPosition = offset;
            var text = on.gameObject.AddComponent<TextMesh>();
            (text.text, text.fontSize, text.fontStyle, text.anchor, text.color) = (words, 80, FontStyle.Bold, TextAnchor.LowerCenter, color);
            return text;
        }

        static bool Inside(Point[] ring, Site s)
        {
            var inside = false;
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
                if (ring[i].lat > s.lat != ring[j].lat > s.lat && s.lng < (ring[j].lon - ring[i].lon) * (s.lat - ring[i].lat) / (ring[j].lat - ring[i].lat) + ring[i].lon)
                    inside = !inside;
            return inside;
        }

        // The horizon bends in the shaders, but labels are plain text and must follow it here.
        void LateUpdate()
        {
            var cam = Horizon.Camera;
            if (cam == null) return;
            var fade = Mathf.InverseLerp(.05f, .4f, Horizon.Overview);
            foreach (var (label, at, texts) in labels)
            {
                if (label.gameObject.activeSelf != fade > 0) label.gameObject.SetActive(fade > 0);
                if (fade == 0) continue;
                label.position = Horizon.Bend(at);
                label.rotation = cam.transform.rotation;
                var size = Vector3.Distance(cam.transform.position, label.position) * .0021f;
                label.localScale = Vector3.one * size;
                foreach (var t in texts)
                {
                    var c = t.color;
                    c.a = fade;
                    t.color = c;
                }
            }
            // From above, pieces grow so they can still be made out.
            var grow = 1 + Horizon.Overview * Mathf.Clamp(Horizon.Distance / 2600, 0, 1.6f);
            foreach (var (piece, _) in pieces) piece.localScale = Vector3.one * grow * (piece.name[0] == '*' ? .72f + .6f * Horizon.Overview : 1.1f) * stretch;
        }
    }
}
