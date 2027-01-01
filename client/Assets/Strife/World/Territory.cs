using System;
using System.Collections.Generic;
using Mapbox.BaseModule.Data.Vector2d;
using Mapbox.BaseModule.Map;
using UnityEngine;

namespace Strife.World
{
    /// Paints zones into textures that every world shader reads, so owning a
    /// zone colors the land itself and borders glow along the real streets.
    public class Territory
    {
        readonly int Size;
        const float Reach = 64; // meters from a border that the distance texture covers

        readonly LatitudeLongitude corner, opposite;
        readonly Texture2D owners, borders;
        readonly byte[] zoneAt; // 0 is outside, else zone + 1
        readonly Color32[] pixels;
        readonly List<int>[] inZone;
        Color32[] shown;
        Vector4 frame;

        public Territory(IReadOnlyList<IReadOnlyList<(double lat, double lng)>> zones, int size = 1536)
        {
            Size = size;
            (zoneAt, pixels) = (new byte[Size * Size], new Color32[Size * Size]);
            double south = 90, north = -90, west = 180, east = -180;
            foreach (var zone in zones)
                foreach (var (lat, lng) in zone)
                    (south, north, west, east) = (Math.Min(south, lat), Math.Max(north, lat), Math.Min(west, lng), Math.Max(east, lng));
            var cos = Math.Cos((south + north) * Math.PI / 360);
            var half = Math.Max((north - south) / 2, (east - west) / 2 * cos) + .001;
            double midLat = (south + north) / 2, midLng = (west + east) / 2;
            corner = new(midLat - half, midLng - half / cos);
            opposite = new(midLat + half, midLng + half / cos);
            var perPixel = (float)(half * 2 * 111000 / Size);

            var distance = new float[Size * Size];
            Array.Fill(distance, Reach);
            for (var z = 0; z < zones.Count; z++)
            {
                var ring = new Vector2[zones[z].Count];
                for (var i = 0; i < ring.Length; i++)
                    ring[i] = new Vector2((float)((zones[z][i].lng - corner.Longitude) / (half * 2 / cos)), (float)((zones[z][i].lat - corner.Latitude) / (half * 2))) * Size;
                Inside(ring, (byte)(z + 1));
                for (var i = 0; i < ring.Length; i++) Near(ring[i], ring[(i + 1) % ring.Length], distance, perPixel);
            }
            var packed = new byte[Size * Size * 2];
            for (var i = 0; i < distance.Length; i++)
            {
                packed[i * 2] = (byte)(distance[i] / Reach * 255);
                packed[i * 2 + 1] = (byte)(zoneAt[i] > 0 ? 255 : 0);
            }
            inZone = new List<int>[zones.Count];
            for (var z = 0; z < zones.Count; z++) inZone[z] = new List<int>();
            for (var i = 0; i < zoneAt.Length; i++) if (zoneAt[i] > 0) inZone[zoneAt[i] - 1].Add(i);
            borders = new Texture2D(Size, Size, TextureFormat.RG16, false, true) { wrapMode = TextureWrapMode.Clamp };
            borders.SetPixelData(packed, 0);
            borders.Apply(false, true);
            owners = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        }

        void Near(Vector2 a, Vector2 b, float[] distance, float perPixel)
        {
            var r = Reach / perPixel;
            for (var y = Mathf.Max(0, (int)(Mathf.Min(a.y, b.y) - r)); y <= Mathf.Min(Size - 1, Mathf.Max(a.y, b.y) + r); y++)
            for (var x = Mathf.Max(0, (int)(Mathf.Min(a.x, b.x) - r)); x <= Mathf.Min(Size - 1, Mathf.Max(a.x, b.x) + r); x++)
            {
                var p = new Vector2(x + .5f, y + .5f);
                var t = Mathf.Clamp01(Vector2.Dot(p - a, b - a) / Mathf.Max((b - a).sqrMagnitude, 1e-6f));
                var d = (p - Vector2.Lerp(a, b, t)).magnitude * perPixel;
                if (d < distance[y * Size + x]) distance[y * Size + x] = d;
            }
        }

        void Inside(Vector2[] ring, byte value)
        {
            var hits = new List<float>();
            for (var y = 0; y < Size; y++)
            {
                hits.Clear();
                for (var i = 0; i < ring.Length; i++)
                {
                    var (a, b) = (ring[i], ring[(i + 1) % ring.Length]);
                    if (a.y > y + .5f != b.y > y + .5f) hits.Add(a.x + (y + .5f - a.y) / (b.y - a.y) * (b.x - a.x));
                }
                hits.Sort();
                for (var i = 0; i + 1 < hits.Count; i += 2)
                    for (var x = Mathf.Max(0, Mathf.CeilToInt(hits[i] - .5f)); x < Mathf.Min(Size, hits[i + 1] - .5f); x++) zoneAt[y * Size + x] = value;
            }
        }

        /// Sets each zone's color; an alpha of 0 means nobody holds it.
        public void Paint(Color32[] zones)
        {
            for (var z = 0; z < zones.Length; z++)
                if (shown == null || !shown[z].Equals(zones[z]))
                    foreach (var i in inZone[z]) pixels[i] = zones[z];
            shown = (Color32[])zones.Clone();
            owners.SetPixelData(pixels, 0);
            owners.Apply(false);
        }

        /// Which zone a spot is in, or -1.
        public int At(Vector3 p)
        {
            int x = (int)((p.x - frame.x) * frame.z * Size), y = (int)((p.z - frame.y) * frame.w * Size);
            return x < 0 || y < 0 || x >= Size || y >= Size ? -1 : zoneAt[y * Size + x] - 1;
        }

        /// Call whenever the map recenters.
        public void Place(IMapInformation map)
        {
            Vector3 a = map.ConvertLatLngToPosition(corner), b = map.ConvertLatLngToPosition(opposite);
            Shader.SetGlobalTexture("_ZoneOwners", owners);
            Shader.SetGlobalTexture("_ZoneBorders", borders);
            Shader.SetGlobalVector("_ZoneFrame", frame = new Vector4(a.x, a.z, 1 / (b.x - a.x), 1 / (b.z - a.z)));
            Shader.SetGlobalFloat("_ZoneReach", Reach);
        }
    }
}
