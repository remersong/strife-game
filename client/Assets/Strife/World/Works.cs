using System.Collections.Generic;
using UnityEngine;

namespace Strife.World
{
    /// What teams build in the practice battle, in meters, for the piece material.
    public static partial class Models
    {
        static readonly Color32 Rock = new(206, 198, 184, 255), RockDark = new(172, 163, 150, 255), Steel = new(134, 148, 160, 255), Walnut = new(122, 78, 48, 255), Lit = new(255, 214, 110, 255);

        static void Side(MeshBuffer b, Color32 color, Vector3 middle, float light, params Vector3[] at)
        {
            var round = new Vector3[at.Length];
            for (var i = 0; i < at.Length; i++) round[i] = (at[i] - middle).normalized;
            Facet(b, color, (rim, _) => new(0, rim, light, 0), .22f, at, round);
        }

        static void Box(MeshBuffer b, Color32 color, Vector3 middle, Vector3 size, Quaternion turn = default, float light = 0)
        {
            if (turn == default) turn = Quaternion.identity;
            Vector3 P(float x, float y, float z) => middle + turn * new Vector3(x * size.x / 2, y * size.y / 2, z * size.z / 2);
            for (var s = -1; s <= 1; s += 2)
            {
                Side(b, color, middle, light, P(s, -1, -1), P(s, -1, 1), P(s, 1, 1), P(s, 1, -1));
                Side(b, color, middle, light, P(-1, s, -1), P(1, s, -1), P(1, s, 1), P(-1, s, 1));
                Side(b, color, middle, light, P(-1, -1, s), P(1, -1, s), P(1, 1, s), P(-1, 1, s));
            }
        }

        static void Gable(MeshBuffer b, Color32 color, Vector3 at, float wide, float high, float deep)
        {
            var middle = at + Vector3.up * high * .35f;
            Vector3 L(float z) => at + new Vector3(-wide / 2, 0, z * deep / 2);
            Vector3 R(float z) => at + new Vector3(wide / 2, 0, z * deep / 2);
            Vector3 T(float z) => at + new Vector3(0, high, z * deep / 2);
            Side(b, color, middle, 0, L(-1), L(1), T(1), T(-1));
            Side(b, color, middle, 0, R(-1), R(1), T(1), T(-1));
            Side(b, color, middle, 0, L(-1), R(-1), R(1), L(1));
            for (var z = -1; z <= 1; z += 2) Side(b, color, middle, 0, L(z), R(z), T(z));
        }

        /// Where troops are raised: a long house in the team's color.
        public static Mesh Barracks(Color32 team)
        {
            var b = new MeshBuffer();
            Box(b, Walnut, new(0, .4f, 0), new(13, .8f, 17));
            Box(b, Cream, new(0, 4, 0), new(11, 7, 15));
            Gable(b, team, new(0, 7.4f, 0), 15, 7, 18);
            Box(b, Walnut, new(3.2f, 13, -3), new(2, 6, 2));
            for (var s = -1; s <= 1; s += 2)
            {
                Box(b, Walnut, new(0, 3, s * 7.5f), new(3, 5, .5f));
                foreach (var x in new[] { -3.6f, 3.6f }) Box(b, Lit, new(x, 4.6f, s * 7.5f), new(1.8f, 2, .4f), default, 1);
                foreach (var z in new[] { -4, 0, 4 }) Box(b, Lit, new(s * 5.5f, 4.6f, z), new(.4f, 2.2f, 2), default, 1);
            }
            return b.ToMesh();
        }

        public static Mesh MortarBase()
        {
            var b = new MeshBuffer();
            Box(b, Walnut, new(0, 1.6f, 0), new(8, 1.4f, 13));
            for (var s = -1; s <= 1; s += 2)
            for (var i = 0; i < 8; i++)
            {
                // Wheels made of eight blocks and a hub.
                var turn = Quaternion.Euler(i * 45, 0, 0);
                Box(b, Maple, new Vector3(s * 5, 4, 1) + turn * Vector3.up * 3, new(1.4f, 1.4f, 2.7f), turn);
                if (i < 4) Box(b, Brass, new(s * 5, 4, 1), new(1, 5.5f, .7f), turn);
            }
            Ball(b, new(7.5f, 1.6f, -4), Vector3.one * 1.7f, Steel, 9, 6, 0, 0);
            Ball(b, new(8.5f, 1.6f, -.5f), Vector3.one * 1.7f, Steel, 9, 6, 0, 0);
            return b.ToMesh();
        }

        /// Points up; tilted toward its target.
        public static Mesh MortarBarrel()
        {
            var b = new MeshBuffer();
            Lathe(b, Steel, 14, Vector3.zero, 0, (0, -3), (3.2f, -2.4f), (3.6f, 0), (3, 9), (3.9f, 9.2f), (4, 11.4f), (2.7f, 11.4f), (2.5f, 8), (0, 8));
            Lathe(b, Brass, 14, Vector3.zero, 0, (3.75f, .4f), (3.8f, 1.9f), (3.5f, 2.1f));
            return b.ToMesh();
        }

        public static Mesh Shot()
        {
            var b = new MeshBuffer();
            Ball(b, Vector3.zero, Vector3.one * 2.4f, Steel, 9, 6, 0, 0);
            return b.ToMesh();
        }

        public static Mesh Windmill(Color32 team)
        {
            var b = new MeshBuffer();
            Lathe(b, Cream, 9, Vector3.zero, 0, (6, 0), (5.6f, 1), (4.2f, 14), (0, 14));
            Lathe(b, team, 9, Vector3.zero, 0, (5.6f, 13.6f), (5.4f, 14.4f), (0, 20.5f));
            Ball(b, new(0, 20.6f, 0), Vector3.one * .7f, Brass, 8, 5, 0, 0);
            Box(b, Walnut, new(0, 2.6f, 5.3f), new(3, 5, 1), Quaternion.Euler(-6, 0, 0));
            Box(b, Lit, new(0, 9, 4.8f), new(2, 2.4f, .6f), Quaternion.Euler(-6, 0, 0), 1);
            return b.ToMesh();
        }

        /// Turns around z.
        public static Mesh Sails()
        {
            var b = new MeshBuffer();
            for (var i = 0; i < 4; i++)
            {
                var q = Quaternion.Euler(0, 0, i * 90);
                Box(b, Walnut, q * new Vector3(0, 5, 0), new(.6f, 10, .5f), q);
                Box(b, Cream, q * new Vector3(1.5f, 6.2f, 0), new(2.6f, 7, .3f), q);
            }
            Ball(b, new(0, 0, .5f), Vector3.one, Brass, 8, 6, 0, 0);
            return b.ToMesh();
        }

        /// Walls all around a block. The ring is in meters around the block's middle.
        public static Mesh Rampart(IReadOnlyList<Vector2> ring, Color32 team)
        {
            var b = new MeshBuffer();
            // Pulled in a little, to stand just inside the border.
            var line = new List<Vector3>();
            foreach (var p in ring)
            {
                var q = p * (1 - Mathf.Min(.3f, 7 / Mathf.Max(1, p.magnitude)));
                var v = new Vector3(q.x, 0, q.y);
                if (line.Count == 0 || (line[^1] - v).magnitude > 9) line.Add(v);
            }
            while (line.Count > 3 && (line[^1] - line[0]).magnitude < 9) line.RemoveAt(line.Count - 1);
            for (var i = 0; i < line.Count; i++)
            {
                Vector3 p = line[i], q = line[(i + 1) % line.Count], along = q - p;
                var turn = Quaternion.LookRotation(along);
                var length = along.magnitude;
                Box(b, Rock, (p + q) / 2 + Vector3.up * 4, new(3.6f, 8, length), turn);
                Box(b, team, (p + q) / 2 + Vector3.up * 8.3f, new(5, 1, length), turn);
                for (var d = 6f; d < length - 4; d += 8) Box(b, RockDark, p + along * (d / length) + Vector3.up * 9.7f, new(4.4f, 2.2f, 3.4f), turn);
                Lathe(b, Rock, 9, p, 0, (4.6f, 0), (4, 11), (4.8f, 11.4f), (4.8f, 13.4f), (0, 13.4f));
                Lathe(b, team, 9, p, 0, (5.4f, 13.2f), (0, 20));
            }
            return b.ToMesh();
        }

        /// Track from the origin to a spot.
        public static Mesh Track(Vector3 to)
        {
            var b = new MeshBuffer();
            var (turn, length) = (Quaternion.LookRotation(to), to.magnitude);
            Vector3 P(float x, float y, float z) => turn * new Vector3(x, y, z);
            foreach (var x in new[] { -2, 2 }) Box(b, Steel, P(x, 1.3f, length / 2), new(.8f, .8f, length), turn);
            for (var d = 1.5f; d < length; d += 4.2f) Box(b, Walnut, P(0, .7f, d), new(7, .7f, 1.7f), turn);
            return b.ToMesh();
        }

        /// A railcar with a few troops aboard. Drives along z.
        public static Mesh Railcar(Color32 team)
        {
            var b = new MeshBuffer();
            Box(b, Maple, new(0, 4, 0), new(5.4f, 3, 10));
            Box(b, Walnut, new(0, 5.7f, 0), new(6, .7f, 10.8f));
            for (var s = -1; s <= 1; s += 2)
                foreach (var z in new[] { -3, 3 }) Ball(b, new(s * 2.4f, 2.4f, z), new(.7f, 1.5f, 1.5f), Steel, 9, 7, 0, 0);
            foreach (var (x, z) in new[] { (-1.2f, -3f), (1.2f, -.6f), (-1, 2.8f) })
            {
                Lathe(b, team, 8, new(x, 6, z), 0, (1.5f, 0), (1, 2.8f), (0, 3));
                Ball(b, new(x, 9.8f, z), Vector3.one * 1.2f, new(238, 194, 150, 255), 8, 6, 0, 0);
                Lathe(b, team, 8, new(x, 10.4f, z), 0, (1.5f, 0), (.9f, 1), (0, 1.2f));
            }
            return b.ToMesh();
        }

        // ---- resources

        /// The colors the four resources go by, everywhere.
        public static readonly Color32[] Goods = { new(218, 158, 96, 255), new(176, 182, 190, 255), new(118, 158, 208, 255), new(250, 208, 84, 255) };

        /// Turns everything added since a point.
        static void Lay(MeshBuffer b, int since, Quaternion turn, Vector3 to)
        {
            for (var i = since; i < b.Points.Count; i++) (b.Points[i], b.Normals[i]) = (turn * b.Points[i] + to, turn * b.Normals[i]);
        }

        /// What a place that makes something shows from afar, around its own middle.
        public static Mesh Good(int kind)
        {
            var b = new MeshBuffer();
            var color = Goods[kind];
            if (kind == 0)
                foreach (var (x, y, z) in new[] { (-3.1f, -2.7f, 0f), (3.1f, -2.7f, .6f), (0f, 2.6f, -.4f) })
                {
                    var since = b.Points.Count;
                    Lathe(b, color, 14, Vector3.zero, 0, (3, -7), (3, 7));
                    foreach (var end in new[] { -1, 1 })
                    {
                        Lathe(b, new(255, 224, 168, 255), 14, Vector3.zero, 0, (0, end * 7.02f), (3, end * 7));
                        Lathe(b, color, 14, Vector3.zero, 0, (1.1f, end * 7.06f), (1.7f, end * 7.06f));
                    }
                    Lay(b, since, Quaternion.Euler(90, 0, 0), new(x, y, z));
                }
            else if (kind == 1)
                foreach (var (x, y, z, r, seed, shade) in new[] { (-2.8f, -1.6f, 0f, 4.4f, 2, 0f), (3.2f, -2.4f, 1f, 3.7f, 5, .16f), (.6f, 2.6f, -.8f, 3.6f, 8, -.16f) })
                    Ball(b, new(x, y, z), new(r, r * .86f, r), Color32.Lerp(color, shade > 0 ? new Color32(90, 98, 112, 255) : new Color32(255, 255, 255, 255), Mathf.Abs(shade)), 7, 5, 0, seed);
            else if (kind == 2)
                foreach (var (x, y, turn) in new[] { (-4.3f, -2.6f, 0f), (4.3f, -2.6f, 0f), (0f, 1.3f, 14f) })
                {
                    // A bar, narrower on top.
                    var (q, middle) = (Quaternion.Euler(0, turn, 0), new Vector3(x, y, 0));
                    Vector3 P(int u, int v, int w) => middle + q * new Vector3(u * (v > 0 ? 2.9f : 3.9f), v * 1.9f, w * (v > 0 ? 6.4f : 7.6f));
                    foreach (var e in new[] { -1, 1 })
                    {
                        Side(b, color, middle, 0, P(e, -1, -1), P(e, -1, 1), P(e, 1, 1), P(e, 1, -1));
                        Side(b, color, middle, 0, P(-1, e, -1), P(1, e, -1), P(1, e, 1), P(-1, e, 1));
                        Side(b, color, middle, 0, P(-1, -1, e), P(1, -1, e), P(1, 1, e), P(-1, 1, e));
                    }
                }
            else
            {
                Ball(b, new(0, 2.2f, 0), new(5.2f, 5.4f, 5.2f), color, 16, 11, 0, 0, 1);
                Lathe(b, color, 16, Vector3.zero, 0, (2.7f, -4), (4, -1));
                foreach (var y in new[] { -4.2f, -5.4f, -6.6f }) Lathe(b, new(118, 126, 142, 255), 14, Vector3.zero, 0, (0, y - .5f), (2.8f, y - .5f), (3, y), (2.8f, y + .5f), (0, y + .5f));
                Lathe(b, new(70, 76, 90, 255), 10, Vector3.zero, 0, (0, -8), (1.4f, -7.4f), (1.8f, -7));
            }
            return b.ToMesh();
        }

        /// The round plate underneath.
        public static Mesh Plate(Color32 color)
        {
            var b = new MeshBuffer();
            Lathe(b, new(255, 255, 255, 255), 28, Vector3.zero, 0, (11.5f, 0), (11.5f, 1), (11, 1.3f), (0, 1.3f));
            Lathe(b, color, 28, Vector3.zero, 0, (9.4f, 1.3f), (9.4f, 1.5f), (0, 1.5f));
            return b.ToMesh();
        }
    }
}
