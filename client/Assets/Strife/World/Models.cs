using UnityEngine;

namespace Strife.World
{
    /// Small models made from code. One unit is a meter. In Data, z is 1 for
    /// parts that light up at night, and w is how leaves are drawn: 0 not a
    /// leaf, 1 solid, 2 a leaf card, whose corner is in x and y.
    public static partial class Models
    {
        static readonly Color32 Bark = new(150, 116, 88, 255);

        /// How one kind of prop is drawn: in detail nearby, simply far away.
        public class Look { public Mesh near, far; public float nearRange, farRange; public bool shadow, leafy, house; }

        /// In the order of the Prop enum.
        public static Look[] Props(bool board, bool craft)
        {
            if (craft) return Carved();
            if (board)
                return new Look[]
                {
                    new() { near = Lollipop(16, 10), far = Lollipop(8, 5), nearRange = 300, farRange = 1.2f, shadow = true, leafy = true },
                    new() { near = Cones(16), far = Cones(7), nearRange = 300, farRange = 1.2f, shadow = true, leafy = true },
                    new() { near = Palm(), far = Palm(), nearRange = 420, farRange = 1, shadow = true, leafy = true },
                    new() { near = Dome(14, 8), far = Dome(7, 4), nearRange = 260, farRange = .5f, leafy = true },
                    new(),
                    new() { near = Lamp(), nearRange = 420 },
                    new() { near = House(), far = House(), nearRange = 420, farRange = 4, shadow = true, house = true },
                    new(), // towers are only carved
                };
            Color32 leaf = new(142, 170, 98, 255), pine = new(104, 142, 104, 255), bush = new(152, 176, 106, 255);
            return new Look[]
            {
                new() { near = Tree(leaf, true), far = Tree(leaf, false), nearRange = 420, farRange = 1, shadow = true, leafy = true },
                new() { near = Conifer(pine, true), far = Conifer(pine, false), nearRange = 420, farRange = 1, shadow = true, leafy = true },
                new() { near = Palm(), far = Palm(), nearRange = 420, farRange = 1, shadow = true, leafy = true },
                new() { near = Shrub(bush, true), far = Shrub(bush, false), nearRange = 260, farRange = .5f, leafy = true },
                new() { near = Tuft(), nearRange = 130, leafy = true },
                new() { near = Lamp(), nearRange = 420 },
                new(), new(), // houses are only on the board
            };
        }

        static Mesh Tree(Color32 green, bool cards)
        {
            var b = new MeshBuffer();
            Lathe(b, Bark, cards ? 7 : 4, Vector3.zero, 0, (.42f, 0), (.24f, 1), (.2f, 2.9f));
            Crown(b, new(0, 4.7f, 0), new(2.6f, 2.3f, 2.6f), green, cards ? 26 : 0, 1);
            Crown(b, new(1.3f, 3.7f, .8f), new(1.7f, 1.4f, 1.7f), green, cards ? 12 : 0, 2);
            Crown(b, new(-1.2f, 3.9f, -.9f), new(1.8f, 1.5f, 1.8f), green, cards ? 12 : 0, 3);
            return b.ToMesh();
        }

        // ---- turned and painted wood

        static readonly Color32 Peg = new(196, 150, 104, 255);

        static Mesh Lollipop(int around, int up)
        {
            var b = new MeshBuffer();
            Lathe(b, Peg, around / 2, Vector3.zero, 0, (.5f, 0), (.42f, 3));
            Ball(b, new(0, 5, 0), new(2.7f, 2.7f, 2.7f), new(126, 178, 92, 255), around, up, 1, 0);
            return b.ToMesh();
        }

        static Mesh Cones(int around)
        {
            var b = new MeshBuffer();
            Lathe(b, Peg, around / 2, Vector3.zero, 0, (.45f, 0), (.45f, 1.6f));
            var green = new Color32(88, 146, 104, 255);
            Lathe(b, green, around, Vector3.zero, 1, (0, 1.4f), (2.4f, 1.4f), (2.4f, 1.7f), (.9f, 4.3f));
            Lathe(b, green, around, Vector3.zero, 1, (.9f, 3.9f), (1.9f, 3.9f), (1.9f, 4.2f), (0, 8.2f));
            return b.ToMesh();
        }

        static Mesh Dome(int around, int up)
        {
            var b = new MeshBuffer();
            Ball(b, new(0, .5f, 0), new(1.4f, 1.1f, 1.4f), new(146, 188, 104, 255), around, up, 1, 0);
            return b.ToMesh();
        }

        /// The one house every home is made from. For the building shader:
        /// w is 5 for walls, 6 for windows and 7 for the roof.
        static Mesh House()
        {
            var b = new MeshBuffer();
            Color32 wall = new(250, 240, 220, 255), roof = new(221, 191, 146, 255), pane = new(150, 128, 104, 255);
            const float x = 3.6f, z = 4.6f, eave = 4.2f, ridge = 7.6f;
            void Face(Color32 color, float kind, Vector3 normal, params Vector3[] p)
            {
                var first = b.Points.Count;
                foreach (var v in p) b.Add(v, normal.normalized, color, new(0, v.y, .5f, kind));
                for (var i = 2; i < p.Length; i++) b.Triangle(first, first + i - 1, first + i);
            }
            for (var s = -1; s <= 1; s += 2)
            {
                Face(wall, 5, new(s, 0, 0), new(s * x, 0, -z), new(s * x, 0, z), new(s * x, eave, z), new(s * x, eave, -z));
                Face(wall, 5, new(0, 0, s), new(-x, 0, s * z), new(x, 0, s * z), new(x, eave, s * z), new(0, ridge, s * z), new(-x, eave, s * z));
                // One window on each side, and a door in front.
                foreach (var at in new[] { -2f, 2 })
                    Face(pane, 6, new(s, 0, 0), new(s * (x + .04f), 1.5f, at - .7f), new(s * (x + .04f), 1.5f, at + .7f), new(s * (x + .04f), 3.1f, at + .7f), new(s * (x + .04f), 3.1f, at - .7f));
                Face(pane, 6, new(0, 0, s), new(-.8f, s > 0 ? 0 : 1.5f, s * (z + .04f)), new(.8f, s > 0 ? 0 : 1.5f, s * (z + .04f)), new(.8f, 3, s * (z + .04f)), new(-.8f, 3, s * (z + .04f)));
                // A thick slab of roof on each side.
                const float over = .7f, thick = .75f;
                var slope = (ridge - eave) / x;
                Vector3 low = new(s * (x + over), eave - over * slope, 0), high = new(0, ridge, 0), up = Vector3.up * thick, end = Vector3.forward * (z + over);
                var n = new Vector3(s * slope, 1, 0);
                Face(roof, 7, n, low + up - end, low + up + end, high + up + end, high + up - end);
                Face(roof, 7, -n, low - end, low + end, high + end, high - end);
                Face(roof, 7, new(s, .2f, 0), low - end, low + end, low + up + end, low + up - end);
                for (var e = -1; e <= 1; e += 2) Face(roof, 7, new(0, 0, e), low + end * e, high + end * e, high + up + end * e, low + up + end * e);
            }
            return b.ToMesh();
        }

        public static Mesh Balloon(Color32 color)
        {
            var b = new MeshBuffer();
            Color32 cream = new(252, 244, 226, 255), rope = new(150, 112, 78, 255);
            // Stripes from bottom to top around an egg shape.
            for (var i = 0; i < 12; i++)
            {
                (float, float) At(int k)
                {
                    var t = k / 12f;
                    return (6.2f * Mathf.Pow(Mathf.Sin(Mathf.PI * (.09f + .91f * t)), .8f) * (.72f + .34f * t), 5 + 14 * t);
                }
                Lathe(b, i / 2 % 2 == 0 ? color : cream, 22, Vector3.zero, 0, At(i), At(i + 1));
            }
            Lathe(b, rope, 10, Vector3.zero, 0, (0, 0), (1.1f, 0), (1.3f, 1.8f), (0, 1.8f));
            for (var i = 0; i < 4; i++) Lathe(b, rope, 3, Quaternion.Euler(0, i * 90, 0) * new Vector3(1.05f, 0, 0), 0, (.07f, 1.8f), (.07f, 5.4f));
            return b.ToMesh();
        }

        public static Mesh Cloud()
        {
            var b = new MeshBuffer();
            Color32 white = new(255, 255, 255, 255);
            Ball(b, new(0, 0, 0), new(11, 6.5f, 8), white, 16, 10, 0, 0);
            Ball(b, new(-10, -1.6f, 1), new(8, 4.6f, 6), white, 14, 8, 0, 0);
            Ball(b, new(10, -1.4f, -1), new(8.5f, 5, 6.5f), white, 14, 8, 0, 0);
            Ball(b, new(17, -2.8f, 0), new(5, 3, 4), white, 12, 7, 0, 0);
            return b.ToMesh();
        }

        public static Mesh Drop()
        {
            var b = new MeshBuffer();
            Ball(b, Vector3.zero, Vector3.one, new(236, 250, 255, 255), 7, 5, 0, 0, Style.Craft ? .2f : 0);
            return b.ToMesh();
        }

        static Mesh Conifer(Color32 green, bool cards)
        {
            var b = new MeshBuffer();
            Lathe(b, Bark, cards ? 6 : 4, Vector3.zero, 0, (.32f, 0), (.2f, 1.8f));
            Crown(b, new(0, 2.6f, 0), new(1.9f, 1.5f, 1.9f), green, cards ? 16 : 0, 4);
            Crown(b, new(0, 4.6f, 0), new(1.4f, 1.7f, 1.4f), green, cards ? 13 : 0, 5);
            Crown(b, new(0, 6.6f, 0), new(.8f, 1.6f, .8f), green, cards ? 8 : 0, 6);
            return b.ToMesh();
        }

        static Mesh Shrub(Color32 green, bool cards)
        {
            var b = new MeshBuffer();
            Crown(b, new(0, .7f, 0), new(1.2f, .9f, 1.2f), green, cards ? 12 : 0, 7);
            return b.ToMesh();
        }

        /// A mass of leaves: a dark solid middle, and leaf cards all around it.
        static void Crown(MeshBuffer b, Vector3 center, Vector3 size, Color32 green, int cards, int seed)
        {
            Ball(b, center, size * (cards > 0 ? .8f : 1), green, cards > 0 ? 9 : 7, cards > 0 ? 6 : 4, 1, seed);
            var random = new System.Random(seed);
            for (var i = 0; i < cards; i++)
            {
                // Evenly spread over a sphere.
                float y = 1 - (i + .5f) / cards * 1.75f, around = i * 2.39996f + seed, flat = Mathf.Sqrt(Mathf.Max(0, 1 - y * y));
                var n = new Vector3(Mathf.Cos(around) * flat, y, Mathf.Sin(around) * flat);
                var at = center + Vector3.Scale(n, size) * .84f;
                var tilt = new Vector3((float)random.NextDouble() - .5f, (float)random.NextDouble() - .5f, (float)random.NextDouble() - .5f) * .9f;
                var facing = Quaternion.LookRotation((n + tilt).normalized) * Quaternion.Euler(0, 0, random.Next(360));
                var half = Mathf.Max(size.x, size.y) * (.5f + (float)random.NextDouble() * .16f);
                int Put(float x, float v)
                {
                    var p = at + facing * new Vector3(x, v) * half;
                    // Round shading: every card is lit as part of the whole crown.
                    return b.Add(p, ((p - center).normalized + n).normalized, green, new(x * .5f + .5f, v * .5f + .5f, 0, 2));
                }
                var (q, r, s, t) = (Put(-1, -1), Put(1, -1), Put(1, 1), Put(-1, 1));
                b.Triangle(q, r, s); b.Triangle(q, s, t);
            }
        }

        static Mesh Palm(int leaves = 13, float broad = .62f)
        {
            var b = new MeshBuffer();
            Lathe(b, new(186, 156, 124, 255), 6, Vector3.zero, 0, (.4f, 0), (.24f, 1.2f), (.2f, 6), (.24f, 10.4f));
            for (var i = 0; i < leaves; i++)
            {
                var turn = Quaternion.Euler(0, leaves == 13 ? i * 27.7f * 5 : i * 360f / leaves, 0);
                var color = Color32.Lerp(new(118, 170, 86, 255), new(88, 146, 80, 255), i % 3 / 2f);
                Vector3 last = new(0, 10.3f, 0);
                float width = .12f, droop = 1.3f + i % 4 * .55f;
                for (var s = 1; s <= 5; s++)
                {
                    var t = s / 5f;
                    var next = new Vector3(0, 10.3f + 1.5f * Mathf.Sin(t * 2.4f) - t * t * droop, t * 3.5f);
                    var wide = Mathf.Sin(t * 2.8f) * broad;
                    // Each leaf is folded down the middle.
                    for (var side = -1; side <= 1; side += 2)
                    {
                        int Put(Vector3 p, float x) => b.Add(turn * (p + new Vector3(x * side, -x * .45f, 0)), turn * new Vector3(side * .5f, .85f, .1f).normalized, color, new(0, 0, 0, 1));
                        var (p, q, r, u) = (Put(last, 0), Put(last, width), Put(next, wide), Put(next, 0));
                        b.Triangle(p, q, r); b.Triangle(p, r, u);
                    }
                    (last, width) = (next, wide);
                }
            }
            return b.ToMesh();
        }

        static Mesh Tuft()
        {
            var b = new MeshBuffer();
            var random = new System.Random(5);
            for (var i = 0; i < 9; i++)
            {
                float angle = i * 2.4f, far = .1f + i * .07f, high = .55f + (float)random.NextDouble() * .5f;
                var at = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                var side = new Vector3(-at.z, 0, at.x) * .09f;
                var low = new Color32(134, 164, 88, 255);
                var tip = new Color32(188, 200, 122, 255);
                var x = b.Add(at * far - side, Vector3.up, low, new(0, 0, 0, 1));
                var y = b.Add(at * far + side, Vector3.up, low, new(0, 0, 0, 1));
                var z = b.Add(at * (far + .28f) + Vector3.up * high, Vector3.up, tip, new(0, 0, 0, 1));
                b.Triangle(x, y, z);
            }
            return b.ToMesh();
        }

        static Mesh Lamp()
        {
            var b = new MeshBuffer();
            var iron = new Color32(96, 104, 108, 255);
            Lathe(b, iron, 6, Vector3.zero, 0, (.28f, 0), (.2f, .5f), (.09f, .7f), (.08f, 5));
            Lathe(b, iron, 6, new(0, 0, .9f), 0, (.42f, 5), (.1f, 5.25f));
            Lathe(b, iron, 4, new(0, 0, .45f), 0, (.07f, 4.98f), (.07f, 5.1f));
            Ball(b, new(0, 4.9f, .9f), Vector3.one * .33f, new(255, 226, 168, 255), 8, 5, 0, 0, 1);
            return b.ToMesh();
        }

        /// A flat square on the ground for the Glow shader, one meter in reach.
        public static Mesh Patch(float size = 1, Vector3 at = default)
        {
            var b = new MeshBuffer();
            int Put(float x, float z) => b.Add(at + new Vector3(x, 0, z) * size, Vector3.up, Color.white, new(x, z, 0, 0));
            var (p, q, r, t) = (Put(-1, -1), Put(1, -1), Put(1, 1), Put(-1, 1));
            b.Triangle(p, q, r); b.Triangle(p, r, t);
            return b.ToMesh();
        }

        public static Mesh Car(Color32 paint)
        {
            var b = new MeshBuffer();
            var glass = new Color32(74, 92, 108, 255);
            Loaf(b, paint, .35f, 1.15f, .95f, 2.2f, .12f);
            Loaf(b, glass, 1.15f, 1.62f, .82f, 1.15f, .2f);
            Loaf(b, paint, 1.62f, 1.72f, .66f, .92f, .06f);
            foreach (var x in new[] { -.8f, .8f })
            {
                foreach (var z in new[] { -1.35f, 1.35f }) Ball(b, new(x, .38f, z), new(.16f, .38f, .38f), new(60, 58, 60, 255), 8, 6, 0, 0);
                Ball(b, new(x * .75f, .8f, 2.16f), new(.2f, .15f, .08f), new(255, 240, 200, 255), 6, 4, 0, 0, 1);
                Ball(b, new(x * .75f, .85f, -2.16f), new(.2f, .12f, .08f), new(240, 70, 50, 255), 6, 4, 0, 0, 1);
            }
            return b.ToMesh();
        }

        /// A rounded slab, narrowing toward the top.
        static void Loaf(MeshBuffer b, Color32 color, float low, float high, float halfX, float halfZ, float taper)
        {
            const int n = 16;
            Vector3 Edge(int i, float shrink)
            {
                var a = (i + .5f) * 2 * Mathf.PI / n;
                float c = Mathf.Cos(a), s = Mathf.Sin(a);
                return new(Mathf.Sign(c) * Mathf.Pow(Mathf.Abs(c), .45f) * (halfX - shrink), 0, Mathf.Sign(s) * Mathf.Pow(Mathf.Abs(s), .45f) * (halfZ - shrink));
            }
            for (var i = 0; i < n; i++)
            {
                Vector3 p = Edge(i, 0), q = Edge(i + 1, 0), r = Edge(i + 1, taper), t = Edge(i, taper);
                Vector3 np = p.normalized + Vector3.up * .15f, nq = q.normalized + Vector3.up * .15f;
                int Put(Vector3 v, float y, Vector3 normal) => b.Add(v + Vector3.up * y, normal.normalized, color, default);
                var (a, c, d, e) = (Put(p, low, np), Put(q, low, nq), Put(r, high, nq), Put(t, high, np));
                b.Triangle(a, c, d); b.Triangle(a, d, e);
                b.Triangle(Put(Vector3.zero, high, Vector3.up), Put(t, high, Vector3.up), Put(r, high, Vector3.up));
            }
        }

        /// A pedal boat shaped like a swan, as on Echo Park Lake.
        public static Mesh Swan()
        {
            var b = new MeshBuffer();
            var white = new Color32(255, 252, 246, 255);
            Ball(b, new(0, .55f, 0), new(1.25f, .8f, 2.1f), white, 16, 9, 0, 0);
            Ball(b, new(0, 1.05f, -1.7f), new(.6f, .55f, .8f), white, 10, 6, 0, 0);
            for (var i = 0; i <= 10; i++)
            {
                var t = i / 10f;
                Ball(b, new(0, .9f + t * 2.5f, 1.55f + Mathf.Sin(t * 5.2f) * .42f), Vector3.one * Mathf.Lerp(.42f, .27f, t), white, 9, 6, 0, 0);
            }
            Ball(b, new(0, 3.5f, 1.35f), new(.36f, .34f, .46f), white, 10, 7, 0, 0);
            Ball(b, new(0, 3.42f, 1.9f), new(.14f, .12f, .36f), new(240, 150, 50, 255), 8, 5, 0, 0);
            return b.ToMesh();
        }

        /// Two raised wings. Squashing it up and down makes it flap.
        public static Mesh Bird()
        {
            var b = new MeshBuffer();
            var white = new Color32(255, 253, 248, 255);
            var light = Style.Craft ? .3f : 0;
            Ball(b, Vector3.zero, new(.16f, .14f, .5f), white, 6, 4, 0, 0, light);
            for (var side = -1; side <= 1; side += 2)
            {
                int Put(float x, float y, float z) => b.Add(new(x * side, y, z), Vector3.up, white, new(0, 0, light, 0));
                var (p, q, r, t, u) = (Put(.1f, 0, .28f), Put(.1f, 0, -.22f), Put(.75f, .42f, -.12f), Put(.7f, .42f, .3f), Put(1.5f, .5f, -.2f));
                b.Triangle(p, q, r); b.Triangle(p, r, t); b.Triangle(t, r, u);
            }
            return b.ToMesh();
        }

        public static Mesh Pawn(Color32 color)
        {
            var b = new MeshBuffer();
            Lathe(b, color, 24, Vector3.zero, 0, (0, 0), (3.4f, 0), (3.4f, .8f), (2.6f, 1.4f), (1.5f, 3), (1.05f, 6.2f), (1.9f, 6.7f), (1.9f, 7.1f), (1, 7.4f));
            Ball(b, new(0, 9.1f, 0), Vector3.one * 2.1f, color, 24, 14, 0, 0);
            return b.ToMesh();
        }

        /// A flag on a round stand. Cities get a taller one on a stone keep.
        public static Mesh Marker(bool city, Color32 color)
        {
            var b = new MeshBuffer();
            var stone = new Color32(247, 240, 226, 255);
            var gold = new Color32(236, 178, 62, 255);
            float foot = 2, pole = 13, cloth = 6;
            Lathe(b, stone, 20, Vector3.zero, 0, (0, 0), (5, 0), (5, 1.2f), (4.2f, 2), (0, 2));
            if (city)
            {
                Lathe(b, stone, 20, Vector3.zero, 0, (8.5f, 0), (8.5f, 2), (6.4f, 3), (5.4f, 17), (6.8f, 19), (6.8f, 22), (5.6f, 22), (5.6f, 20.4f), (0, 20.4f));
                Lathe(b, gold, 20, Vector3.zero, 0, (6.9f, 18.8f), (7.1f, 19.2f), (6.9f, 19.6f));
                for (var i = 0; i < 8; i++)
                {
                    var at = Quaternion.Euler(0, i * 45, 0) * Vector3.forward * 6.2f;
                    Lathe(b, stone, 6, at, 0, (1, 21.8f), (1, 24), (0, 24.3f));
                }
                (foot, pole, cloth) = (20, 40, 10);
            }
            Lathe(b, gold, 6, Vector3.zero, 0, (.35f, foot), (.3f, pole), (.8f, pole + .5f), (0, pole + 1.3f));
            for (var side = -1; side <= 1; side += 2)
            {
                // In strips, so that it can wave.
                const int strips = 8;
                int Put(float t, float edge) => b.Add(new(Mathf.Lerp(.2f, cloth, t), pole - .4f - cloth * .375f * (1 + edge * (1 - t)), side * .06f), Vector3.forward * side, color, new(t * cloth, 0, 0, 0));
                for (var i = 0; i < strips; i++)
                {
                    float t = i / (float)strips, u = (i + 1) / (float)strips;
                    var (p, q, r, v) = (Put(t, -1), Put(t, 1), Put(u, 1), Put(u, -1));
                    b.Triangle(p, q, r); b.Triangle(p, r, v);
                }
            }
            return b.ToMesh();
        }

        /// A shape turned on a lathe, from (radius, height) pairs.
        static void Lathe(MeshBuffer b, Color32 color, int sides, Vector3 at, float sway, params (float radius, float y)[] shape)
        {
            for (var s = 1; s < shape.Length; s++)
            {
                var (low, high) = (shape[s - 1], shape[s]);
                var tilt = new Vector2(high.y - low.y, low.radius - high.radius).normalized;
                for (var i = 0; i < sides; i++)
                {
                    int Put((float radius, float y) p, int k)
                    {
                        var angle = k * 2 * Mathf.PI / sides;
                        var o = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                        return b.Add(at + o * p.radius + Vector3.up * p.y, o * tilt.x + Vector3.up * tilt.y, color, new(0, 0, 0, sway));
                    }
                    var (p, q, r, t) = (Put(low, i), Put(low, i + 1), Put(high, i + 1), Put(high, i));
                    if (low.radius > 0) b.Triangle(p, q, r);
                    if (high.radius > 0) b.Triangle(p, r, t);
                }
            }
        }

        /// A sphere, made lumpy by a seed above 0.
        static void Ball(MeshBuffer b, Vector3 center, Vector3 radius, Color32 color, int around, int up, float leaf, int seed, float light = 0)
        {
            var first = b.Points.Count;
            for (var j = 0; j <= up; j++)
            for (var i = 0; i <= around; i++)
            {
                float a = i % around * 2 * Mathf.PI / around, e = Mathf.PI * (j / (float)up - .5f);
                var n = new Vector3(Mathf.Cos(a) * Mathf.Cos(e), Mathf.Sin(e), Mathf.Sin(a) * Mathf.Cos(e));
                var bump = seed > 0 ? .86f + .28f * Mathf.PerlinNoise(n.x * 1.6f + seed * 9 + 5, n.y * 1.6f + n.z * 1.3f + 5) : 1;
                b.Add(center + Vector3.Scale(n, radius) * bump, new Vector3(n.x / radius.x, n.y / radius.y, n.z / radius.z).normalized, color, new(0, 0, light, leaf));
            }
            for (var j = 0; j < up; j++)
            for (var i = 0; i < around; i++)
            {
                var k = first + j * (around + 1) + i;
                b.Triangle(k, k + 1, k + around + 2);
                b.Triangle(k, k + around + 2, k + around + 1);
            }
        }
    }
}
