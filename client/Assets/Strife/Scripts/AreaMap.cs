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

        static readonly Color32[] Teams = { new(226, 74, 60, 255), new(48, 128, 214, 255), new(244, 178, 44, 255) };
        static readonly Color32 Nobody = new(250, 244, 230, 0);

        readonly List<(Transform label, TextMesh text, bool city)> labels = new();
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
            root = new GameObject(area.name).transform;
            root.SetParent(Map.UnityContext.MapRoot, false);
            // The map uses Web Mercator, which stretches distances away from the equator.
            var meter = 1f / (Mathf.Cos((float)area.lat * Mathf.Deg2Rad) * map.Scale);
            foreach (var s in area.sites)
            {
                var site = new GameObject(s.name, typeof(MeshFilter), typeof(MeshRenderer)).transform;
                site.SetParent(root, false);
                site.localPosition = map.ConvertLatLngToPosition(new LatitudeLongitude(s.lat, s.lng));
                site.localRotation = Quaternion.Euler(0, 25, 0);
                site.localScale = Vector3.one * meter * (s.city ? 1.35f : 1.5f);
                var owner = OwnerOf(Array.FindIndex(area.zones, z => Inside(z.points, s)));
                site.GetComponent<MeshFilter>().sharedMesh = PlantMeshes.Marker(s.city, owner.a == 0 ? new Color32(250, 244, 230, 255) : owner);
                site.GetComponent<MeshRenderer>().sharedMaterial = PieceMaterial;

                var label = new GameObject("Label").transform;
                label.SetParent(site, false);
                label.localPosition = Vector3.up * (s.city ? 45 : 16);
                label.localScale = Vector3.one / site.localScale.x;
                var text = label.gameObject.AddComponent<TextMesh>();
                text.text = s.name;
                text.fontSize = 80;
                text.fontStyle = FontStyle.Bold;
                text.anchor = TextAnchor.LowerCenter;
                text.color = new Color32(58, 44, 36, 255);
                labels.Add((label, text, s.city));
            }
        }

        static bool Inside(Point[] ring, Site s)
        {
            var inside = false;
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
                if (ring[i].lat > s.lat != ring[j].lat > s.lat && s.lng < (ring[j].lon - ring[i].lon) * (s.lat - ring[i].lat) / (ring[j].lat - ring[i].lat) + ring[i].lon)
                    inside = !inside;
            return inside;
        }

        // Labels keep a steady size on screen, and small ones hide when far away.
        void LateUpdate()
        {
            var cam = Camera.main;
            if (cam == null) return;
            var night = Shader.GetGlobalFloat("_Night");
            foreach (var (label, text, city) in labels)
            {
                var distance = Vector3.Distance(cam.transform.position, label.position);
                var visible = distance < (city ? 9000 : 1100);
                if (label.gameObject.activeSelf != visible) label.gameObject.SetActive(visible);
                if (!visible) continue;
                label.rotation = cam.transform.rotation;
                text.characterSize = distance * (city ? .0019f : .0015f);
                text.color = Color.Lerp(new Color32(58, 44, 36, 255), new Color32(255, 240, 214, 255), night * 2);
            }
        }
    }
}
