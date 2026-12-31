using System;
using System.Collections.Generic;
using Mapbox.VectorModule.MeshGeneration;
using Mapbox.VectorTile;
using Mapbox.VectorTile.Geometry;
using UnityEngine;

namespace Strife.World
{
    /// Vertices waiting to become a Unity mesh, which only the main thread can make.
    public class MeshBuffer
    {
        public readonly List<Vector3> Points = new(), Normals = new();
        public readonly List<Color32> Colors = new();
        public readonly List<Vector4> Data = new(); // see Miniature.shader
        public readonly List<int> Triangles = new();

        public int Add(Vector3 point, Vector3 normal, Color32 color, Vector4 data)
        {
            Points.Add(point); Normals.Add(normal); Colors.Add(color); Data.Add(data);
            return Points.Count - 1;
        }

        /// Adds a triangle facing the way its first vertex's normal points.
        public void Triangle(int a, int b, int c)
        {
            var facing = Vector3.Cross(Points[b] - Points[a], Points[c] - Points[a]);
            if (Vector3.Dot(facing, Normals[a]) < 0) (b, c) = (c, b);
            Triangles.Add(a); Triangles.Add(b); Triangles.Add(c);
        }

        public Mesh ToMesh()
        {
            var mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.SetVertices(Points); mesh.SetNormals(Normals); mesh.SetColors(Colors); mesh.SetUVs(0, Data);
            mesh.SetTriangles(Triangles, 0);
            mesh.UploadMeshData(true);
            return mesh;
        }
    }

    public enum Plant { Round, Tall, Palm }

    /// Turns one raw map tile into miniature scenery. Runs on any thread.
    /// Units are map units: meters, stretched by Web Mercator.
    public class TileMesher
    {
        public readonly MeshBuffer Ground = new(), Buildings = new(), Water = new();
        public readonly List<(Plant kind, Vector3 at, float size, float turn)> Plants = new();

        const int Cells = 512;
        const byte Free = 0, Grass = 1, Blocked = 2;
        readonly byte[] cells = new byte[Cells * Cells];
        readonly float size, unit; // tile width, and one real meter
        readonly bool palms;
        readonly System.Random random;

        static readonly Color32 Land = Hex(0xE4D9C1), Walk = Hex(0xF1E9D9), Bank = Hex(0xD9C9A5), Trail = Hex(0xD8BF93);
        static readonly Color32[] Walls = { Hex(0xF6EBDA), Hex(0xEFD9BF), Hex(0xE9C7AE), Hex(0xF3E3B8), Hex(0xD9DED2), Hex(0xE8B99F), Hex(0xF8F2E8), Hex(0xCFD9DC) };
        static readonly Color32[] Towers = { Hex(0xD9CDBD), Hex(0xBFC7CC), Hex(0xE5DCCD), Hex(0xC9A88F), Hex(0xAEBBC2) };
        static readonly Color32[] Roofs = { Hex(0xC4694A), Hex(0xB5573F), Hex(0xA9705A), Hex(0x8A7F78), Hex(0x6F8388), Hex(0xD08A5B) };

        static Color32 Hex(int c) => new((byte)(c >> 16), (byte)(c >> 8), (byte)c, 255);

        public TileMesher(float size, float unit, double latitude, int seed)
        {
            (this.size, this.unit) = (size, unit);
            palms = Math.Abs(latitude) < 35;
            random = new System.Random(seed);
        }

        float Next(float min, float max) => min + (float)random.NextDouble() * (max - min);

        public void Build(VectorTile tile)
        {
            Fill(Ground, new() { new() { new(0, 0), new(size, 0), new(size, -size), new(0, -size) } }, 0, Land, new(0, 0, 0, .5f));
            Each(tile, "landuse", GeomType.POLYGON, (kind, _, rings) => LandUse(kind, rings));
            Each(tile, "water", GeomType.POLYGON, (_, _, rings) => Lake(rings));
            Each(tile, "road", GeomType.LINESTRING, Road);
            Each(tile, "building", GeomType.POLYGON, Building);
            Each(tile, "road", GeomType.LINESTRING, StreetTrees);
            ParkTrees();
        }

        void Each(VectorTile tile, string layerName, GeomType type, Action<string, Dictionary<string, object>, List<List<Vector2>>> use)
        {
            if (!tile.LayerNames().Contains(layerName)) return;
            var layer = tile.GetLayer(layerName);
            for (var i = 0; i < layer.FeatureCount(); i++)
            {
                var feature = layer.GetFeature(i);
                if (feature.GeometryType != type) continue;
                var props = feature.GetProperties();
                var kind = props.TryGetValue("class", out var c) ? c as string : null;
                var parts = new List<List<Vector2>>();
                foreach (var part in feature.Geometry<float>(0))
                {
                    var points = new List<Vector2>(part.Count);
                    foreach (var p in part)
                    {
                        var at = new Vector2(p.X, -p.Y) * (size / layer.Extent);
                        if (points.Count == 0 || (points[^1] - at).sqrMagnitude > .01f) points.Add(at);
                    }
                    parts.Add(points);
                }
                if (type != GeomType.POLYGON)
                {
                    use(kind, props, parts);
                    continue;
                }
                // Outer rings are clockwise here; each is followed by its holes.
                List<List<Vector2>> polygon = null;
                foreach (var ring in parts)
                {
                    if (ring.Count > 1 && (ring[0] - ring[^1]).sqrMagnitude < .01f) ring.RemoveAt(ring.Count - 1);
                    if (ring.Count < 3) continue;
                    var outer = Area(ring) < 0;
                    var cut = Clip(ring);
                    if (outer)
                    {
                        if (polygon != null) use(kind, props, polygon);
                        polygon = cut.Count >= 3 ? new() { cut } : null;
                    }
                    else if (cut.Count >= 3) polygon?.Add(cut);
                }
                if (polygon != null) use(kind, props, polygon);
            }
        }

        // ---- ground

        void LandUse(string kind, List<List<Vector2>> rings)
        {
            var (color, height, plant) = kind switch
            {
                "park" or "grass" or "golf_course" or "cemetery" => (Hex(0x9CC46B), .10f, Grass),
                "wood" or "scrub" or "national_park" => (Hex(0x7FB05C), .12f, Grass),
                "agriculture" => (Hex(0xC9C77A), .08f, Free),
                "pitch" => (Hex(0x86B858), .16f, Blocked),
                "sand" => (Hex(0xEBD9A8), .14f, Blocked),
                "school" or "hospital" => (Hex(0xE9DCC6), .06f, Free),
                "parking" => (Hex(0xCFC6B7), .07f, Blocked),
                _ => (default(Color32), 0f, Free),
            };
            if (height == 0) return;
            Fill(Ground, rings, height * unit, color, new(0, 0, 0, plant == Free ? 0 : 1));
            if (plant != Free) Mark(rings, plant);
        }

        void Lake(List<List<Vector2>> rings)
        {
            Fill(Water, rings, .2f * unit, new Color32(255, 255, 255, 255), default);
            Mark(rings, Blocked);
            foreach (var ring in rings)
            {
                for (var i = 0; i < ring.Count; i++)
                {
                    var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
                    if (!OnEdge(a, b)) Ribbon(new() { a, b }, 1.6f, .26f, Bank, 0);
                }
            }
        }

        static (float half, Color32 color, int rank) RoadStyle(string kind) => kind switch
        {
            "motorway" => (9, Hex(0x8C8580), 7),
            "trunk" => (8, Hex(0x8F8883), 6),
            "primary" => (7.5f, Hex(0x938C86), 5),
            "secondary" => (6.5f, Hex(0x968F88), 4),
            "tertiary" => (5.5f, Hex(0x9A938B), 3),
            "street" or "street_limited" => (4, Hex(0xA19990), 2),
            "motorway_link" or "trunk_link" or "primary_link" or "secondary_link" or "tertiary_link" => (3.5f, Hex(0x938C86), 2),
            "service" => (2, Hex(0xB4AB9E), 1),
            _ => (0, default, 0),
        };

        void Road(string kind, Dictionary<string, object> props, List<List<Vector2>> lines)
        {
            if (props.TryGetValue("structure", out var s) && (string)s == "tunnel") return;
            var (half, color, rank) = RoadStyle(kind);
            foreach (var line in lines)
            {
                if (kind is "path" or "pedestrian" or "track")
                {
                    Ribbon(line, 1.1f, .22f, Trail, 0);
                    MarkLine(line, 1.5f);
                }
                else if (kind is "major_rail" or "minor_rail")
                {
                    Ribbon(line, 1.8f, .3f, Hex(0x8D7B6C), 3);
                    MarkLine(line, 3);
                }
                else if (half > 0)
                {
                    if (rank > 1) Ribbon(line, half + 1.9f, .24f, Walk, 0);
                    Ribbon(line, half, .30f + rank * .025f, color, rank >= 4 ? 2 : rank == 3 ? 1 : 0);
                    MarkLine(line, half + 1.2f);
                }
            }
        }

        /// A flat strip with round joints. Markings: 0 none, 1 center line, 2 lanes, 3 rail ties.
        void Ribbon(List<Vector2> line, float half, float height, Color32 color, int markings)
        {
            half *= unit;
            height *= unit;
            var along = 0f;
            for (var i = 1; i < line.Count; i++)
            {
                var (a, b) = (line[i - 1], line[i]);
                var length = (b - a).magnitude;
                var from = along;
                along += length / unit;
                if (!Crosses(a, b, half) || length < .01f) continue;
                var side = new Vector2(a.y - b.y, b.x - a.x) / length * half;
                int Put(Vector2 p, float across, float at) => Ground.Add(new(p.x, height, p.y), Vector3.up, color, new(across * half / unit, at, markings, 0));
                var (p, q, r, t) = (Put(a - side, -1, from), Put(a + side, 1, from), Put(b + side, 1, along), Put(b - side, -1, along));
                Ground.Triangle(p, q, r);
                Ground.Triangle(p, r, t);
                Disc(b, half, height, color);
                if (i == 1) Disc(a, half, height, color);
            }
        }

        void Disc(Vector2 center, float radius, float height, Color32 color)
        {
            if (!Crosses(center, center, radius)) return;
            const int sides = 8;
            // Just under its strip, so it never covers the markings.
            var y = height - .008f * unit;
            var middle = Ground.Add(new(center.x, y, center.y), Vector3.up, color, default);
            for (var i = 0; i < sides; i++)
            {
                var angle = i * 2 * Mathf.PI / sides;
                Ground.Add(new(center.x + Mathf.Cos(angle) * radius, y, center.y + Mathf.Sin(angle) * radius), Vector3.up, color, default);
            }
            for (var i = 0; i < sides; i++) Ground.Triangle(middle, middle + 1 + i, middle + 1 + (i + 1) % sides);
        }

        // ---- buildings

        void Building(string kind, Dictionary<string, object> props, List<List<Vector2>> rings)
        {
            if (props.TryGetValue("underground", out var under) && under is "true") return;
            float Number(string name) => props.TryGetValue(name, out var v) ? Convert.ToSingle(v) : 0;
            float height = Mathf.Max(Number("height"), 3.2f), bottom = Number("min_height");
            var area = -Area(rings[0]) / (unit * unit);
            if (area < 12) return;
            float around = 0;
            for (var i = 0; i < rings[0].Count; i++) around += (rings[0][i] - rings[0][(i + 1) % rings[0].Count]).magnitude / unit;

            var house = rings.Count == 1 && area < 420 && height < 11 && bottom == 0;
            var wall = house || height < 16 ? Walls[random.Next(Walls.Length)] : Towers[random.Next(Towers.Length)];
            var roof = house ? Roofs[random.Next(Roofs.Length)] : Color32.Lerp(wall, new(255, 250, 240, 255), .45f);
            var inset = house ? Mathf.Min(3.2f, .62f * area / around) : .5f;
            var rise = house ? inset * .75f : .4f;
            var caps = rings.ConvertAll(r => Inset(r, inset * unit));
            if (caps.Exists(c => c == null))
            {
                (inset, rise) = (0, 0);
                caps = rings;
            }
            var data = new Vector4(0, 0, Next(0, 1), house ? 1 : 2);
            float eaves = Mathf.Max(bottom + .5f, height - rise * .5f) * unit, top = eaves + rise * unit;
            for (var r = 0; r < rings.Count; r++)
            {
                var (ring, cap) = (rings[r], caps[r]);
                var along = 0f;
                for (var i = 0; i < ring.Count; i++)
                {
                    var j = (i + 1) % ring.Count;
                    var (a, b) = (ring[i], ring[j]);
                    var length = (b - a).magnitude;
                    if (length < .01f) continue;
                    // Outer rings run clockwise and holes counterclockwise, so out is always on the left.
                    var o = new Vector2(a.y - b.y, b.x - a.x) / length;
                    var normal = new Vector3(o.x, 0, o.y);
                    if (!OnEdge(a, b))
                    {
                        int Put(Vector2 p, float y, float u) => Buildings.Add(new(p.x, y, p.y), normal, wall, new(u, y / unit, data.z, data.w));
                        var u2 = along + length / unit;
                        Quad(Put(a, bottom * unit, along), Put(b, bottom * unit, u2), Put(b, eaves, u2), Put(a, eaves, along));
                        if (rise > 0)
                        {
                            var slope = (normal * rise + Vector3.up * inset).normalized;
                            int Tile(Vector2 p, float y) => Buildings.Add(new(p.x, y, p.y), slope, roof, new(0, y / unit, data.z, 0));
                            Quad(Tile(a, eaves), Tile(b, eaves), Tile(cap[j], top), Tile(cap[i], top));
                        }
                    }
                    along += length / unit;
                }
            }
            Fill(Buildings, caps, top, roof, new(0, height, data.z, 0));
            Mark(rings, Blocked);
        }

        void Quad(int a, int b, int c, int d)
        {
            Buildings.Triangle(a, b, c);
            Buildings.Triangle(a, c, d);
        }

        /// Moves every side inward. Returns null if the shape is too narrow.
        /// Sides on the edge of the tile stay put, so halves of a building still meet.
        List<Vector2> Inset(List<Vector2> ring, float by)
        {
            var n = ring.Count;
            var result = new List<Vector2>(n);
            for (var i = 0; i < n; i++)
            {
                Vector2 before = ring[(i + n - 1) % n], at = ring[i], after = ring[(i + 1) % n];
                Vector2 d1 = (at - before).normalized, d2 = (after - at).normalized;
                Vector2 in1 = new(d1.y, -d1.x), in2 = new(d2.y, -d2.x);
                float m1 = OnEdge(before, at) ? 0 : by, m2 = OnEdge(at, after) ? 0 : by;
                var cross = in1.x * in2.y - in1.y * in2.x;
                var move = Mathf.Abs(cross) < .05f ? in1 * m1 : new Vector2(m1 * in2.y - m2 * in1.y, m2 * in1.x - m1 * in2.x) / cross;
                if (move.magnitude > by * 3) return null;
                result.Add(at + move);
            }
            for (var i = 0; i < n; i++) // a side that flipped direction has collapsed
                if (Vector2.Dot(ring[(i + 1) % n] - ring[i], result[(i + 1) % n] - result[i]) < 0) return null;
            return result;
        }

        // ---- plants

        void StreetTrees(string kind, Dictionary<string, object> props, List<List<Vector2>> lines)
        {
            if (kind is not ("street" or "tertiary" or "secondary")) return;
            var offset = (RoadStyle(kind).half + 3.6f) * unit;
            var palmStreet = palms && random.NextDouble() < .3;
            foreach (var line in lines)
            {
                var wait = Next(4, 16) * unit;
                for (var i = 1; i < line.Count; i++)
                {
                    var (a, b) = (line[i - 1], line[i]);
                    var length = (b - a).magnitude;
                    var dir = (b - a) / Mathf.Max(length, .01f);
                    for (; wait < length; wait += Next(11, 26) * unit)
                    {
                        var side = random.Next(2) * 2 - 1;
                        TryPlant(a + dir * wait + new Vector2(-dir.y, dir.x) * side * offset, palmStreet ? Plant.Palm : Plant.Round, Next(.95f, 1.4f), false);
                    }
                    wait -= length;
                }
            }
        }

        void ParkTrees()
        {
            var step = 9 * unit;
            for (var x = step / 2; x < size; x += step)
            for (var y = step / 2; y < size; y += step)
            {
                var at = new Vector2(x + Next(-.45f, .45f) * step, -y + Next(-.45f, .45f) * step);
                var pick = random.NextDouble();
                var clump = Mathf.PerlinNoise(at.x / unit / 55 + 7, at.y / unit / 55 + 900);
                if (CellAt(at) == Free)
                {
                    // Backyards.
                    if (random.NextDouble() < clump * .55f) TryPlant(at, palms && pick < .12 ? Plant.Palm : Plant.Round, Next(.7f, 1.25f), false);
                    continue;
                }
                if (clump < .38f) continue;
                TryPlant(at, palms && pick < .14 ? Plant.Palm : pick < .4 ? Plant.Tall : Plant.Round, Next(1.1f, 1.9f), true);
            }
        }

        byte CellAt(Vector2 at) =>
            cells[Mathf.Clamp(Mathf.FloorToInt(-at.y / size * Cells), 0, Cells - 1) * Cells + Mathf.Clamp(Mathf.FloorToInt(at.x / size * Cells), 0, Cells - 1)];

        void TryPlant(Vector2 at, Plant kind, float scale, bool onGrass)
        {
            int x = Mathf.FloorToInt(at.x / size * Cells), y = Mathf.FloorToInt(-at.y / size * Cells);
            if (x < 1 || y < 1 || x >= Cells - 1 || y >= Cells - 1) return;
            var margin = onGrass ? 1 : 0;
            for (var i = -margin; i <= margin; i++)
            for (var j = -margin; j <= margin; j++)
            {
                var cell = cells[(y + j) * Cells + x + i];
                if (cell == Blocked || onGrass && cell != Grass) return;
            }
            Plants.Add((kind, new(at.x, .1f * unit, at.y), scale * unit, Next(0, 360)));
        }

        // ---- shapes

        static float Area(List<Vector2> ring)
        {
            var sum = 0f;
            for (var i = 0; i < ring.Count; i++)
            {
                var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
                sum += a.x * b.y - b.x * a.y;
            }
            return sum / 2;
        }

        bool Crosses(Vector2 a, Vector2 b, float margin) =>
            Mathf.Max(a.x, b.x) > -margin && Mathf.Min(a.x, b.x) < size + margin && Mathf.Min(a.y, b.y) < margin && Mathf.Max(a.y, b.y) > -size - margin;

        bool OnEdge(Vector2 a, Vector2 b)
        {
            const float e = .02f;
            return a.x < e && b.x < e || a.x > size - e && b.x > size - e || a.y > -e && b.y > -e || a.y < e - size && b.y < e - size;
        }

        /// Cuts a ring to the tile, since neighboring tiles repeat what crosses the border.
        List<Vector2> Clip(List<Vector2> ring)
        {
            for (var side = 0; side < 4 && ring.Count > 0; side++)
            {
                float Inside(Vector2 p) => side switch { 0 => p.x, 1 => size - p.x, 2 => -p.y, _ => size + p.y };
                var next = new List<Vector2>(ring.Count + 4);
                for (var i = 0; i < ring.Count; i++)
                {
                    var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
                    float da = Inside(a), db = Inside(b);
                    if (da >= 0) next.Add(a);
                    if (da >= 0 != db >= 0) next.Add(Vector2.Lerp(a, b, da / (da - db)));
                }
                ring = next;
            }
            return ring;
        }

        static void Fill(MeshBuffer into, List<List<Vector2>> rings, float height, Color32 color, Vector4 data)
        {
            var points = new List<List<Vector3>>(rings.Count);
            foreach (var ring in rings) points.Add(ring.ConvertAll(p => new Vector3(p.x, 0, p.y)));
            var flat = EarcutLibrary.Flatten(points);
            var triangles = EarcutLibrary.Earcut(flat.Vertices, flat.Holes, 2);
            var first = into.Points.Count;
            foreach (var ring in rings)
                foreach (var p in ring) into.Add(new(p.x, height, p.y), Vector3.up, color, data);
            for (var i = 0; i + 2 < triangles.Count; i += 3) into.Triangle(first + triangles[i], first + triangles[i + 1], first + triangles[i + 2]);
        }

        // ---- what is where, to keep plants off roads and roofs

        void Mark(List<List<Vector2>> rings, byte value)
        {
            var scale = Cells / size;
            var hits = new List<float>();
            for (var y = 0; y < Cells; y++)
            {
                var at = -(y + .5f) / scale;
                hits.Clear();
                foreach (var ring in rings)
                    for (var i = 0; i < ring.Count; i++)
                    {
                        var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
                        if (a.y > at != b.y > at) hits.Add((a.x + (at - a.y) / (b.y - a.y) * (b.x - a.x)) * scale);
                    }
                hits.Sort();
                for (var i = 0; i + 1 < hits.Count; i += 2)
                    for (var x = Mathf.Max(0, Mathf.CeilToInt(hits[i] - .5f)); x < Mathf.Min(Cells, hits[i + 1] - .5f); x++)
                        if (value == Blocked || cells[y * Cells + x] == Free) cells[y * Cells + x] = value;
            }
        }

        void MarkLine(List<Vector2> line, float half)
        {
            var scale = Cells / size;
            var reach = half * unit * scale;
            for (var i = 1; i < line.Count; i++)
            {
                var (a, b) = (line[i - 1], line[i]);
                var steps = Mathf.CeilToInt((b - a).magnitude * scale);
                for (var s = 0; s <= steps; s++)
                {
                    var p = Vector2.Lerp(a, b, s / Mathf.Max(1f, steps)) * scale;
                    for (var y = Mathf.Max(0, Mathf.FloorToInt(-p.y - reach)); y <= Mathf.Min(Cells - 1, -p.y + reach); y++)
                    for (var x = Mathf.Max(0, Mathf.FloorToInt(p.x - reach)); x <= Mathf.Min(Cells - 1, p.x + reach); x++)
                        cells[y * Cells + x] = Blocked;
                }
            }
        }
    }
}
