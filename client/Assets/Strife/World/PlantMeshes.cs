using UnityEngine;

namespace Strife.World
{
    /// Small models made from code: plants, the player's piece and markers.
    public static class PlantMeshes
    {
        static readonly Color32 Bark = new(139, 101, 72, 255);

        /// In the order of the Plant enum. One unit is a meter.
        public static Mesh[] All() => new[] { Round(), Tall(), Palm() };

        static Mesh Round()
        {
            var b = new MeshBuffer();
            Lathe(b, Bark, 5, Vector3.zero, 0, (.35f, 0), (.25f, 2.4f));
            Ball(b, new(0, 4.4f, 0), 2.7f, new(104, 158, 76, 255), 1);
            Ball(b, new(1.5f, 3.6f, .6f), 1.7f, new(92, 146, 70, 255), 2);
            Ball(b, new(-1.2f, 3.7f, -1f), 1.8f, new(116, 168, 82, 255), 3);
            return b.ToMesh();
        }

        static Mesh Tall()
        {
            var b = new MeshBuffer();
            var green = new Color32(70, 126, 78, 255);
            Lathe(b, Bark, 5, Vector3.zero, 0, (.3f, 0), (.3f, 1.4f));
            Lathe(b, green, 7, Vector3.zero, 1, (.2f, 1.1f), (1.9f, 1.5f), (1.5f, 3.6f), (.9f, 6f), (0, 8.2f));
            return b.ToMesh();
        }

        static Mesh Palm()
        {
            var b = new MeshBuffer();
            Lathe(b, new(171, 138, 104, 255), 5, Vector3.zero, 0, (.34f, 0), (.22f, 5), (.2f, 10.4f));
            for (var i = 0; i < 9; i++)
            {
                var turn = Quaternion.Euler(0, i * 40 + i % 2 * 13, 0);
                var color = i % 2 == 0 ? new Color32(98, 152, 78, 255) : new Color32(82, 136, 72, 255);
                Vector3 last = new(0, 10.3f, 0);
                var width = .35f;
                for (var s = 1; s <= 4; s++)
                {
                    var t = s / 4f;
                    var next = new Vector3(0, 10.3f + 1.3f * Mathf.Sin(t * 2.6f) - t * t * 1.9f, t * 3.4f);
                    var wide = Mathf.Sin(t * 2.7f) * .75f;
                    var normal = turn * Vector3.Cross(next - last, Vector3.right).normalized;
                    if (normal.y < 0) normal = -normal;
                    int Put(Vector3 p, float x) => b.Add(turn * (p + Vector3.right * x), normal, color, new(0, 0, 0, 1));
                    var (p, q, r, u) = (Put(last, -width), Put(last, width), Put(next, wide), Put(next, -wide));
                    b.Triangle(p, q, r); b.Triangle(p, r, u);
                    (last, width) = (next, wide);
                }
            }
            return b.ToMesh();
        }

        public static Mesh Pawn(Color32 color)
        {
            var b = new MeshBuffer();
            Lathe(b, color, 24, Vector3.zero, 0, (0, 0), (3.4f, 0), (3.4f, .8f), (2.6f, 1.4f), (1.5f, 3), (1.05f, 6.2f), (1.9f, 6.7f), (1.9f, 7.1f), (1, 7.4f));
            Ball(b, new(0, 9.1f, 0), 2.1f, color, 0);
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
                var a = b.Add(new(.2f, pole - .4f, side * .06f), Vector3.forward * side, color, default);
                var c = b.Add(new(.2f, pole - .4f - cloth * .75f, side * .06f), Vector3.forward * side, color, default);
                var d = b.Add(new(cloth, pole - .4f - cloth * .375f, side * .06f), Vector3.forward * side, color, default);
                b.Triangle(a, c, d);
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

        /// A sphere; a seed above 0 makes it lumpy and lets it sway.
        static void Ball(MeshBuffer b, Vector3 center, float radius, Color32 color, int seed)
        {
            int around = seed > 0 ? 8 : 20, up = seed > 0 ? 5 : 12, first = b.Points.Count;
            for (var j = 0; j <= up; j++)
            for (var i = 0; i <= around; i++)
            {
                float a = i % around * 2 * Mathf.PI / around, e = Mathf.PI * (j / (float)up - .5f);
                var n = new Vector3(Mathf.Cos(a) * Mathf.Cos(e), Mathf.Sin(e), Mathf.Sin(a) * Mathf.Cos(e));
                var bump = seed > 0 ? .86f + .28f * Mathf.PerlinNoise(n.x * 1.6f + seed * 9 + 5, n.y * 1.6f + n.z * 1.3f + 5) : 1;
                b.Add(center + n * radius * bump, n, color, new(0, 0, 0, seed > 0 ? 1 : 0));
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
