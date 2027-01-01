using System;
using System.Collections.Generic;
using Mapbox.VectorModule.MeshGeneration;
using Mapbox.VectorTile;
using Mapbox.VectorTile.Geometry;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace Strife.World
{
    /// Vertices waiting to become a Unity mesh, which only the main thread can make.
    public class MeshBuffer
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Packed
        {
            public Vector3 point;
            public sbyte nx, ny, nz, unused;
            public Color32 color;
            public ushort x, y, z, w;
        }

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
            var packed = new Packed[Points.Count];
            for (var i = 0; i < packed.Length; i++)
            {
                var (n, d) = (Normals[i], Data[i]);
                packed[i] = new Packed
                {
                    point = Points[i], color = Colors[i],
                    nx = (sbyte)(n.x * 127), ny = (sbyte)(n.y * 127), nz = (sbyte)(n.z * 127),
                    x = Mathf.FloatToHalf(d.x), y = Mathf.FloatToHalf(d.y), z = Mathf.FloatToHalf(d.z), w = Mathf.FloatToHalf(d.w),
                };
            }
            var mesh = new Mesh { indexFormat = IndexFormat.UInt32 };
            mesh.SetVertexBufferParams(packed.Length,
                new VertexAttributeDescriptor(VertexAttribute.Position),
                new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.SNorm8, 4),
                new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float16, 4));
            mesh.SetVertexBufferData(packed, 0, 0, packed.Length);
            mesh.SetTriangles(Triangles, 0);
            // The horizon bends far things down, so leave room for that.
            var bounds = new Bounds(Points.Count > 0 ? Points[0] : default, Vector3.zero);
            foreach (var p in Points) bounds.Encapsulate(p);
            bounds.Encapsulate(bounds.min + Vector3.down * 500);
            mesh.bounds = bounds;
            mesh.UploadMeshData(true);
            return mesh;
        }
    }

    /// Small things repeated all over a tile.
    public enum Prop { Round, Tall, Palm, Bush, Tuft, Lamp, House, Tower }

    /// Turns one raw map tile into miniature scenery. Runs on any thread.
    /// Units are map units: meters, stretched by Web Mercator.
    public class TileMesher
    {
        public readonly MeshBuffer Ground = new(), Buildings = new(), Water = new();
        public readonly List<(Prop kind, Vector3 at, float size, float turn)> Props = new();
        public readonly List<(List<Vector3> line, float half)> Streets = new();
        public readonly List<Vector3> Moorings = new(); // open water, for boats

        /// Outlines of large buildings and water, which nothing can stand on.
        public readonly List<List<Vector2>> Solids = new();
        const int Cells = 512;
        const byte Free = 0, Grass = 1, Blocked = 2;
        readonly byte[] cells = new byte[Cells * Cells];
        byte[] lawns; // as cells, before anything is built on them
        readonly float size, unit; // tile width, and one real meter
        readonly bool palms, board, craft; // board: only simple wooden shapes; craft: carved ones
        readonly List<(Vector2 at, float reach)> houses = new();
        readonly System.Random random;

        // Soft and close together, so that game pieces are the brightest things around.
        static readonly Color32 Land = Hex(0xC3D197), Walk = Hex(0xF4EEDD), Bank = Hex(0xE8DDBB), Trail = Hex(0xEADFBC), Trim = Hex(0xFBF6EA);
        static readonly Color32[] Walls = { Hex(0xF8F0E2), Hex(0xF3E6D2), Hex(0xF0DFCB), Hex(0xF6ECCF), Hex(0xE8E9DF), Hex(0xF2DDCF), Hex(0xFBF7EF), Hex(0xE4E9E8) };
        static readonly Color32[] Towers = { Hex(0xEBE3D6), Hex(0xDCE1E2), Hex(0xF0EADF), Hex(0xE6D8CA), Hex(0xD3DBDE) };
        static readonly Color32[] Roofs = { Hex(0xC9A58D), Hex(0xBE9C8A), Hex(0xB9AFA4), Hex(0xA9ABA8), Hex(0xD2B79A), Hex(0xB3A191) };

        static Color32 Hex(int c) => new((byte)(c >> 16), (byte)(c >> 8), (byte)c, 255);

        public TileMesher(float size, float unit, double latitude, int seed, bool board, bool craft)
        {
            (this.size, this.unit, this.board, this.craft) = (size, unit, board, craft);
            palms = Math.Abs(latitude) < 35;
            random = new System.Random(seed);
        }

        float Next(float min, float max) => min + (float)random.NextDouble() * (max - min);

        public void Build(VectorTile tile)
        {
            // Flat things are cut into small pieces, so that they follow the horizon.
            const int grid = 40;
            for (var y = 0; y <= grid; y++)
            for (var x = 0; x <= grid; x++)
            {
                var k = Ground.Add(new(size * x / grid, 0, -size * y / grid), Vector3.up, board ? Hex(0xD3DDAE) : Land, new(0, 0, 0, .5f));
                if (x == grid || y == grid) continue;
                Ground.Triangles.AddRange(new[] { k, k + 1, k + grid + 2, k, k + grid + 2, k + grid + 1 });
            }
            Each(tile, "landuse", GeomType.POLYGON, (kind, _, rings) => LandUse(kind, rings));
            Each(tile, "water", GeomType.POLYGON, (_, _, rings) => Lake(rings));
            lawns = (byte[])cells.Clone();
            Each(tile, "road", GeomType.LINESTRING, Road);
            Each(tile, "building", GeomType.POLYGON, Building);
            Each(tile, "road", GeomType.LINESTRING, StreetTrees);
            Greenery();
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
                "park" or "grass" or "golf_course" or "cemetery" => (Hex(0x93C364), .10f, Grass),
                "wood" or "scrub" or "national_park" => (Hex(0x82B35C), .12f, Grass),
                "agriculture" => (Hex(0xD3D08E), .08f, Free),
                "pitch" => (Hex(0x86BD5E), .16f, Blocked),
                "sand" => (Hex(0xF1E2B6), .14f, Blocked),
                "parking" => (Hex(0xDDD6C6), .07f, Blocked),
                _ => (default(Color32), 0f, Free),
            };
            if (height == 0) return;
            if (board)
            {
                if (kind is "parking" or "agriculture") return;
                color = kind == "sand" ? color : Hex(0xA3CB78);
                if (kind == "pitch") plant = Free;
            }
            Fill(Ground, rings, height * unit, color, new(0, 0, 0, plant == Free ? 0 : 1), true);
            if (plant != Free) Mark(rings, plant);
        }

        void Lake(List<List<Vector2>> rings)
        {
            Fill(Water, rings, .2f * unit, new Color32(255, 255, 255, 255), default, true);
            Mark(rings, Blocked);
            Solids.Add(rings[0]);
            foreach (var ring in rings)
            {
                for (var i = 0; i < ring.Count; i++)
                {
                    var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
                    if (!OnEdge(a, b)) Ribbon(new() { a, b }, 1.6f, .26f, Bank, 0);
                }
            }
            for (var tries = 0; tries < 60 && Moorings.Count < 7; tries++)
            {
                var p = new Vector2(Next(0, size), -Next(0, size));
                if (Contains(rings, p, 26 * unit) && !Moorings.Exists(m => (new Vector2(m.x, m.z) - p).magnitude < 45 * unit)) Moorings.Add(new(p.x, .2f * unit, p.y));
            }
        }

        static (float half, Color32 color, int rank) RoadStyle(string kind) => kind switch
        {
            "motorway" => (9, Hex(0xA9A39C), 7),
            "trunk" => (8, Hex(0xACA69F), 6),
            "primary" => (7.5f, Hex(0xAFA9A1), 5),
            "secondary" => (6.5f, Hex(0xB2ACA4), 4),
            "tertiary" => (5.5f, Hex(0xB6B0A7), 3),
            "street" or "street_limited" => (4.4f, Hex(0xBBB5AB), 2),
            "motorway_link" or "trunk_link" or "primary_link" or "secondary_link" or "tertiary_link" => (3.5f, Hex(0xAFA9A1), 2),
            "service" => (1.8f, Hex(0xCBC5B8), 1),
            _ => (0, default, 0),
        };

        void Road(string kind, Dictionary<string, object> props, List<List<Vector2>> lines)
        {
            if (props.TryGetValue("structure", out var s) && (string)s == "tunnel") return;
            // Every street already gets sidewalks of its own.
            if (props.TryGetValue("type", out var t) && t is "sidewalk" or "crossing") return;
            var (half, color, rank) = RoadStyle(kind);
            foreach (var line in lines)
            {
                if (board)
                {
                    // Pale strips set into the board, and only the ones that matter.
                    if (half > 0 && rank > 1)
                    {
                        Ribbon(line, half + .8f, .30f + rank * .01f, Hex(rank > 3 ? 0xF1E2BE : 0xF6EDD6), 0);
                        MarkLine(line, half + 2);
                        Streets.Add((line.ConvertAll(p => new Vector3(p.x, .38f * unit, p.y)), half));
                    }
                    else if (kind is "path" or "pedestrian" && line.Count > 1 && OnLawn(line))
                    {
                        Ribbon(line, 1.3f, .22f, Hex(0xF1E6C6), 0);
                        MarkLine(line, 1.5f);
                    }
                    continue;
                }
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
                    if (rank >= 2) Streets.Add((line.ConvertAll(p => new Vector3(p.x, (.33f + rank * .025f) * unit, p.y)), half));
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
                var from = along % 90;
                along = from + length / unit;
                if (!Crosses(a, b, half) || length < .01f) continue;
                var side = new Vector2(a.y - b.y, b.x - a.x) / length * half;
                int Put(Vector2 p, float across, float at) => Ground.Add(new(p.x, height, p.y), Vector3.up, color, new(across * half / unit, at, markings, 0));
                var pieces = Mathf.CeilToInt(length / (40 * unit));
                int left = Put(a - side, -1, from), right = Put(a + side, 1, from);
                for (var n = 1; n <= pieces; n++)
                {
                    var t = n / (float)pieces;
                    var (p, at) = (Vector2.Lerp(a, b, t), Mathf.Lerp(from, along, t));
                    int nextLeft = Put(p - side, -1, at), nextRight = Put(p + side, 1, at);
                    Ground.Triangle(left, right, nextRight);
                    Ground.Triangle(left, nextRight, nextLeft);
                    (left, right) = (nextLeft, nextRight);
                }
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
            if (board)
            {
                Block(rings[0], area, height);
                return;
            }
            float around = 0;
            for (var i = 0; i < rings[0].Count; i++) around += (rings[0][i] - rings[0][(i + 1) % rings[0].Count]).magnitude / unit;

            var house = rings.Count == 1 && area < 420 && height < 11 && bottom == 0;
            var wall = house || height < 16 ? Walls[random.Next(Walls.Length)] : Towers[random.Next(Towers.Length)];
            var luck = Next(0, 1);
            var data = new Vector4(0, 0, luck, house ? 1 : 2);
            var roof = house ? Roofs[random.Next(Roofs.Length)] : Color32.Lerp(wall, new(214, 208, 198, 255), .6f);
            // Roofs carry a 3, and take the color of whoever holds the land.
            var tiles = new Vector4(0, 0, luck, 3);
            float top = Mathf.Max(bottom + 1, height) * unit, low = bottom * unit;
            Mark(rings, Blocked);

            // Whole rows of windows that fit under the roof, plus the random number.
            Vector4 Rows(float upTo) => new(0, 0, Mathf.Floor((upTo / unit - .7f) / (house ? 2.8f : 3.1f)) + Mathf.Min(luck, .97f), data.w);

            void Band(List<List<Vector2>> from, float y1, List<List<Vector2>> to, float y2, Color32 color, Vector4 d, bool inward = false)
            {
                for (var r = 0; r < from.Count; r++)
                {
                    var along = 0f;
                    for (var i = 0; i < from[r].Count; i++)
                    {
                        var j = (i + 1) % from[r].Count;
                        var (a, b) = (from[r][i], from[r][j]);
                        var length = (b - a).magnitude;
                        if (length < .01f) continue;
                        if (!OnEdge(rings[r][i], rings[r][j]))
                        {
                            var normal = Vector3.Cross(new Vector3(to[r][i].x - a.x, y2 - y1, to[r][i].y - a.y), new Vector3(b.x - a.x, 0, b.y - a.y)).normalized;
                            // Rings run so that out is always on the left.
                            var left = new Vector3(a.y - b.y, 0, b.x - a.x) * (inward ? -1 : 1);
                            if (Mathf.Abs(normal.y) > .98f ? normal.y < 0 : Vector3.Dot(normal, left) < 0) normal = -normal;
                            int Put(Vector2 p, float y, float u) => Buildings.Add(new(p.x, y, p.y), normal, color, new(u, y / unit, d.z, d.w));
                            var u2 = along + length / unit;
                            Quad(Put(a, y1, along), Put(b, y1, u2), Put(to[r][j], y2, u2), Put(to[r][i], y2, along));
                        }
                        along = (along + length / unit) % 170;
                    }
                }
            }

            List<List<Vector2>> Move(float by)
            {
                var moved = rings.ConvertAll(r => Inset(r, by * unit));
                return moved.Exists(m => m == null) ? null : moved;
            }

            var plain = new Vector4(0, 0, luck, 0);
            var inset = house ? Mathf.Min(3.6f, .72f * area / around) : .55f;
            var cap = Move(inset) ?? Move(inset * .5f);
            if (cap == null)
            {
                Band(rings, low, rings, top, wall, Rows(top));
                Fill(Buildings, rings, top, roof, tiles);
                return;
            }
            if (house)
            {
                // A pitched roof that overhangs the walls, with a pale edge.
                var eaves = Mathf.Max(low + 2 * unit, top - inset * .38f * unit);
                var over = Move(-.5f) ?? rings;
                Band(rings, low, rings, eaves, wall, Rows(eaves - .1f * unit));
                Band(over, eaves - .12f * unit, over, eaves + .22f * unit, Trim, plain);
                var ridge = eaves + (.22f + inset * .78f) * unit;
                Band(over, eaves + .22f * unit, cap, ridge, roof, tiles);
                Fill(Buildings, cap, ridge, roof, tiles);
                if (area > 80 && luck < .55f) Box(cap[0][0] + (cap[0][cap[0].Count / 2] - cap[0][0]) * .3f, ring: rings[0], .9f, .9f, ridge - .8f * unit, ridge + 1.3f * unit, Hex(0xC98F78));
            }
            else
            {
                // A flat roof behind a low wall, with machinery on it.
                var deck = top - .8f * unit;
                Band(rings, low, rings, top, wall, Rows(top - .6f * unit));
                Band(rings, top, cap, top, Trim, plain);
                Band(cap, top, cap, deck, wall, plain, true);
                Fill(Buildings, cap, deck, roof, tiles);
                var center = Vector2.zero;
                foreach (var p in rings[0]) center += p / rings[0].Count;
                for (var i = 0; i < Mathf.Min(6, area / 260); i++)
                {
                    var p = Vector2.Lerp(rings[0][random.Next(rings[0].Count)], center, Next(.25f, .95f));
                    if (Contains(rings, p, 2.6f * unit)) Box(p, rings[0], Next(1.6f, 3.4f), Next(1.4f, 2.4f), deck, deck + Next(.9f, 1.9f) * unit, Hex(0xE2E0DA));
                }
            }
        }

        /// Homes become little wooden houses, all from the same mold, and
        /// anything larger a plain block with rounded edges.
        void Block(List<Vector2> ring, float area, float height)
        {
            if (area < 45) return;
            var center = Vector2.zero;
            var (longest, along) = (0f, Vector2.up);
            var cut = false;
            for (var i = 0; i < ring.Count; i++)
            {
                var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
                center += a / ring.Count;
                cut |= OnEdge(a, b);
                if ((b - a).magnitude > longest) (longest, along) = ((b - a).magnitude, b - a);
            }
            if (area < 480 && height < 13)
            {
                if (cut) return;
                var scale = Mathf.Clamp(Mathf.Sqrt(area) / 12.5f, .85f, 1.35f) * unit;
                var reach = 6.2f * scale;
                foreach (var h in houses)
                    if ((h.at - center).sqrMagnitude < (h.reach + reach) * (h.reach + reach)) return;
                houses.Add((center, reach));
                Mark(new() { ring }, Blocked);
                if (craft)
                {
                    // The town is only a backdrop, so some homes are left out and none stands out.
                    if (random.NextDouble() < .38) return;
                    Props.Add((Prop.House, new(center.x, .1f * unit, center.y), scale * .86f, Mathf.Atan2(along.x, along.y) * Mathf.Rad2Deg));
                    return;
                }
                // A garden around it.
                var ahead = along.normalized * 8.2f * scale;
                var side = new Vector2(ahead.y, -ahead.x) * .82f;
                var garden = Clip(new() { center - ahead * .7f - side, center - ahead - side * .6f, center - ahead + side * .6f, center - ahead * .7f + side,
                    center + ahead * .7f + side, center + ahead + side * .6f, center + ahead - side * .6f, center + ahead * .7f - side });
                if (garden.Count > 2 && !garden.Exists(p => lawns[Mathf.Clamp((int)(-p.y / size * Cells), 0, Cells - 1) * Cells + Mathf.Clamp((int)(p.x / size * Cells), 0, Cells - 1)] == Blocked)) Fill(Ground, new() { garden }, .14f * unit, Hex(0xB4D088), new(0, 0, 0, 1));
                Props.Add((Prop.House, new(center.x, .1f * unit, center.y), scale, Mathf.Atan2(along.x, along.y) * Mathf.Rad2Deg));
                return;
            }
            // Smooth away every small corner.
            ring = new(ring);
            while (ring.Count > 4)
            {
                var (least, which) = (3.2f * unit, -1);
                for (var i = 0; i < ring.Count; i++)
                {
                    Vector2 a = ring[(i + ring.Count - 1) % ring.Count], b = ring[i], c = ring[(i + 1) % ring.Count];
                    if (OnEdge(a, b) || OnEdge(b, c)) continue;
                    var d = (c - a).normalized;
                    var off = Mathf.Abs((b.x - a.x) * d.y - (b.y - a.y) * d.x);
                    if (off < least) (least, which) = (off, i);
                }
                if (which < 0) break;
                ring.RemoveAt(which);
            }
            var rings = new List<List<Vector2>> { ring };
            Mark(rings, Blocked);
            Solids.Add(rings[0]);
            var top = Mathf.Clamp(5 + height * .5f, 7, 42) * unit;
            var wall = Hex(0xF4E9D2);
            var painted = Hex(0xDDBF92);
            List<Vector2> low = ring, cap = Inset(ring, 1.1f * unit) ?? Inset(ring, .5f * unit);
            var shoulder = cap == null ? top : top - 1.1f * unit;
            void Band(List<Vector2> from, float y1, List<Vector2> to, float y2, Color32 color, float kind)
            {
                var run = 0f;
                for (var i = 0; i < from.Count; i++)
                {
                    var j = (i + 1) % from.Count;
                    var (a, b) = (from[i], from[j]);
                    var length = (b - a).magnitude;
                    if (length < .01f || OnEdge(ring[i], ring[j])) continue;
                    var left = new Vector3(a.y - b.y, 0, b.x - a.x) / length;
                    var normal = kind == 4 ? left : (left + Vector3.up).normalized;
                    int Put(Vector2 p, float y, float u) => Buildings.Add(new(p.x, y, p.y), normal, color, new(u, y / unit, shoulder / unit, kind));
                    Quad(Put(a, y1, run), Put(b, y1, run + length / unit), Put(to[j], y2, run + length / unit), Put(to[i], y2, run));
                    run = (run + length / unit) % 170;
                }
            }
            Band(ring, 0, ring, shoulder, wall, 4);
            if (cap != null) Band(ring, shoulder, cap, top, painted, 3);
            Fill(Buildings, new() { cap ?? ring }, top, painted, new(0, 0, .5f, 3));
        }

        /// A small box lined up with a building's first wall.
        void Box(Vector2 at, List<Vector2> ring, float wide, float deep, float low, float high, Color32 color)
        {
            var x = (ring[1] - ring[0]).normalized;
            var z = new Vector2(-x.y, x.x);
            (x, z) = (x * wide * unit / 2, z * deep * unit / 2);
            var c = new[] { at - x - z, at + x - z, at + x + z, at - x + z };
            void Side(Vector3 a, Vector3 b, Vector3 d, Vector3 e, Vector3 normal)
            {
                int Put(Vector3 p) => Buildings.Add(p, normal, color, new(0, p.y / unit, 0, 0));
                Quad(Put(a), Put(b), Put(d), Put(e));
            }
            for (var i = 0; i < 4; i++)
            {
                var (a, b) = (c[i], c[(i + 1) % 4]);
                var mid = (a + b) / 2 - at;
                Side(new(a.x, low, a.y), new(b.x, low, b.y), new(b.x, high, b.y), new(a.x, high, a.y), new Vector3(mid.x, 0, mid.y).normalized);
            }
            Side(new(c[0].x, high, c[0].y), new(c[1].x, high, c[1].y), new(c[2].x, high, c[2].y), new(c[3].x, high, c[3].y), Vector3.up);
        }

        /// Whether a point is inside, and at least so far from every side.
        static bool Contains(List<List<Vector2>> rings, Vector2 p, float margin)
        {
            var inside = false;
            foreach (var ring in rings)
                for (var i = 0; i < ring.Count; i++)
                {
                    var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
                    if (a.y > p.y != b.y > p.y && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
                    var t = Mathf.Clamp01(Vector2.Dot(p - a, b - a) / Mathf.Max((b - a).sqrMagnitude, 1e-6f));
                    if ((p - Vector2.Lerp(a, b, t)).sqrMagnitude < margin * margin) return false;
                }
            return inside;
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
                if (move.magnitude > Mathf.Abs(by) * 3) return null;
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
            var offset = (RoadStyle(kind).half + (board ? 4.4f : 3.6f)) * unit;
            var palmStreet = palms && random.NextDouble() < .3;
            foreach (var line in lines)
            {
                var lamp = 12 * unit;
                var left = 1;
                for (var i = 1; i < line.Count; i++)
                {
                    var length = (line[i] - line[i - 1]).magnitude;
                    var dir = (line[i] - line[i - 1]) / Mathf.Max(length, .01f);
                    for (; lamp < length; lamp += (board ? 60 : 38) * unit, left = -left)
                    {
                        var p = line[i - 1] + dir * lamp + new Vector2(-dir.y, dir.x) * left * (offset - 2.6f * unit);
                        if (p.x > 0 && p.x < size && p.y < 0 && p.y > -size)
                            Props.Add((Prop.Lamp, new(p.x, .24f * unit, p.y), unit, Mathf.Atan2(-dir.y * -left, dir.x * -left) * Mathf.Rad2Deg));
                    }
                    lamp -= length;
                }
                var wait = Next(4, 16) * unit;
                for (var i = 1; i < line.Count; i++)
                {
                    var (a, b) = (line[i - 1], line[i]);
                    var length = (b - a).magnitude;
                    var dir = (b - a) / Mathf.Max(length, .01f);
                    for (; wait < length; wait += Next(11, 26) * unit * (board ? 2 : 1))
                    {
                        var side = random.Next(2) * 2 - 1;
                        TryPlant(a + dir * wait + new Vector2(-dir.y, dir.x) * side * offset, palmStreet ? Prop.Palm : Prop.Round, Next(.95f, 1.4f), false);
                    }
                    wait -= length;
                }
            }
        }

        void Greenery()
        {
            var step = (board ? 11 : 8.5f) * unit;
            for (var x = step / 2; x < size; x += step)
            for (var y = step / 2; y < size; y += step)
            {
                var at = new Vector2(x + Next(-.45f, .45f) * step, -y + Next(-.45f, .45f) * step);
                var pick = random.NextDouble();
                var clump = Mathf.PerlinNoise(at.x / unit / 55 + 7, at.y / unit / 55 + 900); // groves and clearings
                if (CellAt(at) == Free)
                {
                    // Backyards.
                    if (random.NextDouble() < clump * (craft ? .2f : board ? .5f : .8f))
                        TryPlant(at, pick < (craft ? .22 : board ? .1 : .45) ? Prop.Bush : palms && pick < .53 ? Prop.Palm : pick < .6 ? Prop.Tall : Prop.Round, Next(.7f, 1.2f), false);
                }
                else if (clump > (craft ? .52f : .4f)) TryPlant(at, palms && pick < .12 ? Prop.Palm : pick < .3 ? Prop.Tall : pick < .5 ? Prop.Bush : Prop.Round, Next(1, 1.7f), true);
            }
            if (board && !craft) return;
            step = (craft ? 7 : 3.6f) * unit;
            for (var x = step / 2; x < size; x += step)
            for (var y = step / 2; y < size; y += step)
            {
                var at = new Vector2(x + Next(-.5f, .5f) * step, -y + Next(-.5f, .5f) * step);
                var cell = CellAt(at);
                if (craft && Mathf.PerlinNoise(at.x / unit / 23 + 40, at.y / unit / 23 + 700) < .66f || craft && cell != Grass) continue;
                if (cell == Grass || cell == Free && random.NextDouble() < .3) TryPlant(at, Prop.Tuft, Next(.7f, 1.5f), cell == Grass);
            }
        }

        /// Whether most of a line lies in a park.
        bool OnLawn(List<Vector2> line)
        {
            var hits = 0;
            const int tries = 9;
            for (var i = 0; i < tries; i++)
            {
                var t = (i + .5f) / tries * (line.Count - 1);
                var p = Vector2.Lerp(line[(int)t], line[(int)t + 1], t % 1);
                int x = Mathf.FloorToInt(p.x / size * Cells), y = Mathf.FloorToInt(-p.y / size * Cells);
                if (x >= 0 && y >= 0 && x < Cells && y < Cells && lawns[y * Cells + x] == Grass) hits++;
            }
            return hits > tries / 2;
        }

        byte CellAt(Vector2 at) =>
            cells[Mathf.Clamp(Mathf.FloorToInt(-at.y / size * Cells), 0, Cells - 1) * Cells + Mathf.Clamp(Mathf.FloorToInt(at.x / size * Cells), 0, Cells - 1)];

        void TryPlant(Vector2 at, Prop kind, float scale, bool onGrass)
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
            Props.Add((kind, new(at.x, .1f * unit, at.y), scale * unit, Next(0, 360)));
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

        static void Fill(MeshBuffer into, List<List<Vector2>> rings, float height, Color32 color, Vector4 data, bool flat_ = false)
        {
            var points = new List<List<Vector3>>(rings.Count);
            foreach (var ring in rings) points.Add(ring.ConvertAll(p => new Vector3(p.x, 0, p.y)));
            var flat = EarcutLibrary.Flatten(points);
            var triangles = EarcutLibrary.Earcut(flat.Vertices, flat.Holes, 2);
            var first = into.Points.Count;
            foreach (var ring in rings)
                foreach (var p in ring) into.Add(new(p.x, height, p.y), Vector3.up, color, data);
            var middles = new Dictionary<(int, int), int>();
            for (var i = 0; i + 2 < triangles.Count; i += 3) Split(first + triangles[i], first + triangles[i + 1], first + triangles[i + 2]);

            void Split(int a, int b, int c)
            {
                float Long(int p, int q) => (into.Points[p] - into.Points[q]).sqrMagnitude;
                float ab = Long(a, b), bc = Long(b, c), ca = Long(c, a);
                if (Mathf.Max(ab, bc, ca) < 50 * 50 || !flat_)
                {
                    into.Triangle(a, b, c);
                    return;
                }
                if (bc >= ab && bc >= ca) (a, b, c) = (b, c, a);
                else if (ca >= ab) (a, b, c) = (c, a, b);
                var key = (Mathf.Min(a, b), Mathf.Max(a, b));
                if (!middles.TryGetValue(key, out var m)) middles[key] = m = into.Add((into.Points[a] + into.Points[b]) / 2, Vector3.up, color, data);
                Split(a, m, c);
                Split(m, b, c);
            }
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
