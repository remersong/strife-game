using System;
using System.Collections.Generic;
using Mapbox.BaseModule.Data.Vector2d;
using Mapbox.BaseModule.Map;
using Mapbox.Example.Scripts.Map;
using Mapbox.LocationModule.Helpers;
using UnityEngine;

namespace Strife
{
    /// Draws an area's zones and landmarks on the map.
    public class AreaMap : MonoBehaviour
    {
        [Serializable] public class Area { public string name; public double lat, lng; public Site[] sites; public Zone[] zones; }
        [Serializable] public class Site { public string name; public bool city; public double lat, lng; }
        [Serializable] public class Zone { public string id; public Point[] points; }
        [Serializable] public class Point { public double lat, lon; }

        const float ReachMeters = 60; // matches ReachMeters in the server's rules

        public MapboxMapBehaviour Map;
        public ShiftMapForDistance Recenter;
        public TextAsset AreaFile;
        public Material CityMaterial, BlockMaterial, ZoneMaterial;

        readonly List<(Transform label, TextMesh text, bool city)> labels = new();
        Area area;
        Transform root;

        void Awake()
        {
            area = JsonUtility.FromJson<Area>(AreaFile.text);
            Map.Initialized += _ => Draw();
            Recenter.OnRecentered += _ => Draw();
        }

        Vector3 Place(double lat, double lng) =>
            Map.MapboxMap.MapInformation.ConvertLatLngToPosition(new LatitudeLongitude(lat, lng));

        void Draw()
        {
            if (root != null) Destroy(root.gameObject);
            labels.Clear();
            root = new GameObject(area.name).transform;
            root.SetParent(Map.UnityContext.MapRoot, false);
            // The map uses Web Mercator, which stretches distances away from the equator.
            var meter = 1f / (Mathf.Cos((float)area.lat * Mathf.Deg2Rad) * Map.MapboxMap.MapInformation.Scale);

            foreach (var z in area.zones)
            {
                var points = Array.ConvertAll(z.points, p => Place(p.lat, p.lon) + Vector3.up * meter * 3);
                Line("Zone " + z.id, root, points, ZoneMaterial, 5 * meter);
            }
            foreach (var s in area.sites) AddSite(s, meter);
        }

        void AddSite(Site s, float meter)
        {
            var site = new GameObject(s.name).transform;
            site.SetParent(root, false);
            site.localPosition = Place(s.lat, s.lng);
            var material = s.city ? CityMaterial : BlockMaterial;
            float height = (s.city ? 90 : 30) * meter, width = (s.city ? 16 : 9) * meter;

            var pillar = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Destroy(pillar.GetComponent<Collider>());
            pillar.transform.SetParent(site, false);
            pillar.transform.localScale = new Vector3(width, height / 2, width); // cylinders are 2 units tall
            pillar.transform.localPosition = Vector3.up * height / 2;
            pillar.GetComponent<Renderer>().sharedMaterial = material;

            var ring = new Vector3[48];
            for (var i = 0; i < ring.Length; i++)
            {
                var a = i * 2 * Mathf.PI / ring.Length;
                ring[i] = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * ReachMeters * meter + Vector3.up * meter * 2;
            }
            Line("Reach", site, ring, material, 2.5f * meter);

            var label = new GameObject("Label").transform;
            label.SetParent(site, false);
            label.localPosition = Vector3.up * (height + 14 * meter);
            var text = label.gameObject.AddComponent<TextMesh>();
            text.text = s.name;
            text.fontSize = 64;
            text.anchor = TextAnchor.LowerCenter;
            text.alignment = TextAlignment.Center;
            text.color = s.city ? new Color(1, .83f, .45f) : Color.white;
            labels.Add((label, text, s.city));
        }

        static void Line(string name, Transform parent, Vector3[] points, Material material, float width)
        {
            var line = new GameObject(name).AddComponent<LineRenderer>();
            line.transform.SetParent(parent, false);
            line.transform.localRotation = Quaternion.Euler(90, 0, 0); // lie flat on the ground
            line.alignment = LineAlignment.TransformZ;
            line.useWorldSpace = false;
            line.loop = true;
            line.numCornerVertices = 2;
            line.widthMultiplier = width;
            line.sharedMaterial = material;
            line.positionCount = points.Length;
            var flat = Quaternion.Inverse(line.transform.localRotation);
            for (var i = 0; i < points.Length; i++) line.SetPosition(i, flat * points[i]);
        }

        // Labels keep a steady size on screen, and small ones hide when far away.
        void LateUpdate()
        {
            var cam = Camera.main;
            if (cam == null) return;
            foreach (var (label, text, city) in labels)
            {
                var distance = Vector3.Distance(cam.transform.position, label.position);
                var visible = distance < (city ? 5000 : 700);
                if (label.gameObject.activeSelf != visible) label.gameObject.SetActive(visible);
                if (!visible) continue;
                label.rotation = cam.transform.rotation;
                text.characterSize = distance * (city ? .0042f : .0032f);
            }
        }
    }
}
