using System;
using UnityEngine;

namespace Strife.World
{
    /// Models for the workshop look, meant to seem cut and painted by hand.
    /// Every face carries how close it is to an edge, where paint wears off:
    /// in x for plants and houses, and in y for loose pieces.
    public static partial class Models
    {
        static readonly Color32 Maple = new(214, 172, 124, 255), Brass = new(226, 172, 74, 255), Cream = new(250, 238, 214, 255);

        static Look[] Carved() => new Look[]
        {
            new() { near = CarvedBall(14, 11), far = CarvedBall(8, 6), nearRange = 260, farRange = 1.2f, shadow = true, leafy = true },
            new() { near = Twist(20, 11), far = Twist(10, 5), nearRange = 260, farRange = 1.2f, shadow = true, leafy = true },
            new() { near = Palm(8, 1.05f), far = Palm(8, 1.05f), nearRange = 420, farRange = 1, shadow = true, leafy = true },
            new() { near = Tiers(18), far = Tiers(8), nearRange = 260, farRange = 1.2f, shadow = true, leafy = true },
            new() { near = Flowers(), nearRange = 210, leafy = true },
            new() { near = Lamp(), nearRange = 420 },
            new() { near = Cottage(true), far = Cottage(false), nearRange = 330, farRange = 4, shadow = true, house = true },
            new() { near = Turret(12, true), far = Turret(7, false), nearRange = 330, farRange = 4, shadow = true, house = true },
        };

        /// One flat cut of the knife: a face with a soft, worn border.
        static void Facet(MeshBuffer b, Color32 color, Func<float, float, Vector4> data, float border, Vector3[] at, Vector3[] round)
        {
            var middle = Vector3.zero;
            foreach (var p in at) middle += p / at.Length;
            var flat = Vector3.Cross(at[1] - at[0], at[^1] - at[0]);
            if (flat.sqrMagnitude < 1e-8f) flat = Vector3.Cross(at[2] - at[1], at[^1] - at[1]);
            flat.Normalize();
            if (Vector3.Dot(flat, round[0] + round[^1]) < 0) flat = -flat;
            int n = at.Length, first = b.Points.Count;
            for (var i = 0; i < n; i++) b.Add(at[i], (round[i] + flat * .25f).normalized, color, data(1, at[i].y));
            for (var i = 0; i < n; i++)
            {
                var p = Vector3.MoveTowards(at[i], middle, Mathf.Min(border, (middle - at[i]).magnitude * .5f));
                b.Add(p, (flat * .5f + round[i] * .5f).normalized, color, data(0, p.y));
            }
            for (var i = 0; i < n; i++)
            {
                var j = (i + 1) % n;
                b.Triangle(first + i, first + j, first + n + j);
                b.Triangle(first + i, first + n + j, first + n + i);
            }
            for (var i = 2; i < n; i++) b.Triangle(first + n, first + n + i - 1, first + n + i);
        }

        /// Something turned and then cut into facets. The surface gives a radius
        /// for a turn (0 to 1) and a step up the profile.
        static void Carve(MeshBuffer b, Color32 color, int sides, int rows, float w, float border, Func<float, float, Vector3> surface)
        {
            Vector3 Out(float u, float v)
            {
                const float e = .02f;
                var du = surface(u + e, v) - surface(u - e, v);
                var dv = surface(u, Mathf.Min(1, v + e)) - surface(u, Mathf.Max(0, v - e));
                var n = Vector3.Cross(dv, du);
                if (n.sqrMagnitude < 1e-9f) return v > .5f ? Vector3.up : Vector3.down;
                return n.normalized;
            }
            for (var j = 0; j < rows; j++)
            for (var i = 0; i < sides; i++)
            {
                // Rows are staggered, as cuts by hand would be.
                float u0 = i / (float)sides, u1 = (i + 1f) / sides, v0 = j / (float)rows, v1 = (j + 1f) / rows;
                Facet(b, color, (rim, _) => new(rim, rim, 0, w), border,
                    new[] { surface(u0, v0), surface(u1, v0), surface(u1, v1), surface(u0, v1) }, new[] { Out(u0, v0), Out(u1, v0), Out(u1, v1), Out(u0, v1) });
            }
        }

        static float Rough(float u, float v, float seed) => Mathf.PerlinNoise(Mathf.Cos(u * 6.2832f) * 1.3f + seed * 7 + 9, Mathf.Sin(u * 6.2832f) * 1.3f + v * 4 + seed * 3 + 9) - .5f;

        static Mesh CarvedBall(int sides, int rows)
        {
            var b = new MeshBuffer();
            Lathe(b, Maple, 7, Vector3.zero, 0, (.62f, 0), (.4f, .7f), (.36f, 3.2f));
            Carve(b, new(140, 176, 104, 255), sides, rows, 1, .16f, (u, v) =>
            {
                float turn = (u + v * .35f) * 2 * Mathf.PI, up = (v - .5f) * Mathf.PI, r = 2.8f * (1 + Rough(u + v * .35f, v, 1) * .34f);
                return new Vector3(Mathf.Cos(turn) * Mathf.Cos(up) * r, 5.1f + Mathf.Sin(up) * r * 1.06f, Mathf.Sin(turn) * Mathf.Cos(up) * r);
            });
            return b.ToMesh();
        }

        /// A tall cone twisted like a soft ice cream.
        static Mesh Twist(int sides, int rows)
        {
            var b = new MeshBuffer();
            Lathe(b, Maple, 7, Vector3.zero, 0, (.6f, 0), (.42f, .6f), (.42f, 1.8f));
            Carve(b, new(104, 150, 116, 255), sides, rows, 1, .1f, (u, v) =>
            {
                var turn = (u + v * .55f) * 2 * Mathf.PI;
                var r = 2.5f * Mathf.Pow(1 - v, .8f) * Mathf.SmoothStep(0, 1, v * 9 + .25f) * (1 + .2f * Mathf.Cos(u * 2 * Mathf.PI * 5));
                return new Vector3(Mathf.Cos(turn) * r, 1.5f + v * 8.2f, Mathf.Sin(turn) * r);
            });
            return b.ToMesh();
        }

        /// Three discs on a peg, like a stacking toy.
        static Mesh Tiers(int sides)
        {
            var b = new MeshBuffer();
            Lathe(b, Maple, 6, Vector3.zero, 0, (.4f, 0), (.32f, 6.7f), (0, 7.1f));
            for (var i = 0; i < 3; i++)
            {
                float r = 2.4f - i * .6f, y = 1.7f + i * 1.75f;
                Carve(b, new(150, 184, 116, 255), sides, 3, 1, .12f, (u, v) =>
                {
                    var turn = (u + i * .13f) * 2 * Mathf.PI;
                    var far = r * Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Lerp(.06f, .94f, v)), .45f) * (1 + Rough(u, 0, i + 2) * .14f);
                    return new Vector3(Mathf.Cos(turn) * far, y + v * 1.15f + Rough(u, 1, i) * .2f, Mathf.Sin(turn) * far);
                });
            }
            return b.ToMesh();
        }

        /// The player: a small wooden traveler, a little shorter than a house.
        public static Mesh PuppetBody(Color32 coat)
        {
            var b = new MeshBuffer();
            Color32 dark = new(84, 58, 44, 255), skin = new(232, 186, 138, 255), trim = Color32.Lerp(coat, Cream, .75f);
            // A flared coat with a pale hem and collar.
            Lathe(b, coat, 14, Vector3.zero, 0, (0, 1.5f), (1.2f, 1.5f), (1.25f, 1.75f), (.95f, 2.8f), (.72f, 3.7f), (.4f, 3.95f), (0, 3.95f));
            Lathe(b, trim, 14, Vector3.zero, 0, (1.2f, 1.42f), (1.32f, 1.5f), (1.31f, 1.72f), (1.2f, 1.8f));
            Lathe(b, trim, 12, Vector3.zero, 0, (.5f, 3.7f), (.72f, 3.8f), (.66f, 4), (.3f, 4.1f));
            foreach (var y in new[] { 2.3f, 2.85f, 3.35f }) Ball(b, new(0, y, 1.16f - (y - 1.75f) * .23f), Vector3.one * .12f, Brass, 7, 5, 0, 0);
            // Head, with a turned peg for a nose.
            Ball(b, new(0, 4.75f, 0), new(.84f, .86f, .84f), skin, 18, 12, 0, 0);
            Ball(b, new(0, 4.7f, .98f), new(.12f, .12f, .36f), new(214, 142, 98, 255), 8, 6, 0, 0);
            foreach (var x in new[] { -.3f, .3f })
            {
                Ball(b, new(x, 4.92f, .77f), new(.1f, .14f, .07f), dark, 7, 6, 0, 0);
                Ball(b, new(x * 1.7f, 4.58f, .66f), new(.14f, .1f, .06f), new(226, 128, 104, 255), 7, 5, 0, 0);
            }
            // A short felt hat in the team's color, with a feather in its band.
            Lathe(b, coat, 16, Vector3.zero, 0, (0, 5.16f), (1.02f, 5.26f), (1.04f, 5.36f), (.78f, 5.34f));
            Lathe(b, trim, 14, Vector3.zero, 0, (.8f, 5.3f), (.77f, 5.54f), (.7f, 5.56f));
            Lathe(b, coat, 14, Vector3.zero, 0, (.75f, 5.5f), (.66f, 5.9f), (.42f, 6.12f), (0, 6.16f));
            for (var i = 0; i < 4; i++) Ball(b, new(.8f + i * .07f, 5.6f + i * .24f, -.1f - i * .13f), new(.07f, .2f, .15f - i * .02f), Cream, 7, 5, 0, 0);
            // A bedroll and pack on the back.
            Ball(b, new(0, 2.85f, -1.02f), new(.66f, .72f, .42f), Maple, 10, 8, 0, 0);
            Ball(b, new(0, 3.65f, -.92f), new(.8f, .27f, .27f), Cream, 10, 6, 0, 0);
            return b.ToMesh();
        }

        /// Hangs from the hip.
        public static Mesh PuppetLeg()
        {
            var b = new MeshBuffer();
            Lathe(b, Maple, 8, Vector3.zero, 0, (0, -1.6f), (.2f, -1.6f), (.24f, 0), (0, .1f));
            Ball(b, new(0, -1.62f, .16f), new(.34f, .28f, .56f), new(96, 64, 46, 255), 9, 7, 0, 0);
            return b.ToMesh();
        }

        /// Hangs from the shoulder.
        public static Mesh PuppetArm(Color32 coat)
        {
            var b = new MeshBuffer();
            Lathe(b, coat, 8, Vector3.zero, 0, (0, -1.25f), (.3f, -1.25f), (.22f, 0), (0, .15f));
            Ball(b, new(0, -1.4f, 0), Vector3.one * .23f, new(232, 186, 138, 255), 8, 6, 0, 0);
            return b.ToMesh();
        }

        /// A slatted box with brass corners, its lid ajar on a warm light.
        public static Mesh Crate()
        {
            var b = new MeshBuffer();
            void Box(Color32 color, Vector3 middle, Vector3 half, float light = 0, float tilt = 0)
            {
                var turn = Quaternion.Euler(tilt, 0, 0);
                foreach (var face in new[] { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back })
                {
                    var side = Mathf.Abs(face.y) > .5f ? Vector3.right : Vector3.up;
                    var other = Vector3.Cross(face, side);
                    Vector3 At(float s, float t) => middle + turn * Vector3.Scale(face + side * s + other * t, half);
                    var n = turn * face;
                    var at = new[] { At(-1, -1), At(1, -1), At(1, 1), At(-1, 1) };
                    var round = new Vector3[4];
                    for (var i = 0; i < 4; i++) round[i] = (n * 2 + (at[i] - middle).normalized).normalized;
                    Facet(b, color, (rim, _) => new(0, rim, light, 0), .14f, at, round);
                }
            }
            Color32 slat = new(222, 160, 96, 255), dark = new(176, 112, 66, 255);
            const float w = 3, d = 2.3f;
            for (var i = 0; i < 3; i++)
            {
                var y = .75f + i * 1.3f;
                foreach (var s in new[] { -1, 1 })
                {
                    Box(slat, new(0, y, s * d), new(w, .55f, .18f));
                    Box(slat, new(s * w, y, 0), new(.18f, .55f, d));
                }
            }
            foreach (var x in new[] { -1, 1 })
            foreach (var z in new[] { -1, 1 })
                Box(Brass, new(x * w, 2.05f, z * d), new(.42f, 2.1f, .42f));
            Box(dark, new(0, .3f, 0), new(w, .2f, d));
            Box(new(255, 214, 130, 255), new(0, 3.3f, 0), new(w - .3f, .1f, d - .3f), 1);
            Box(slat, new(0, 5, -.5f), new(w + .35f, .3f, d + .35f), 0, -17);
            Box(Brass, new(0, 5.35f, -.4f), new(.5f, .12f, d + .4f), 0, -17);
            return b.ToMesh();
        }

        /// Painted discs on short pegs.
        static Mesh Flowers()
        {
            var b = new MeshBuffer();
            Color32[] paints = { new(246, 214, 130, 255), new(244, 236, 220, 255), new(228, 152, 160, 255) };
            for (var i = 0; i < 3; i++)
            {
                var at = Quaternion.Euler(0, i * 130, 0) * Vector3.forward * (.7f + i * .2f);
                float high = 1 + i * .3f;
                Lathe(b, new(122, 158, 96, 255), 4, at, 0, (.09f, 0), (.07f, high));
                for (var k = 0; k < 5; k++)
                    Ball(b, at + Quaternion.Euler(0, k * 72, 0) * Vector3.forward * .34f + Vector3.up * high, new(.26f, .1f, .26f), paints[i], 6, 4, 0, 0);
                Ball(b, at + Vector3.up * (high + .05f), new(.2f, .14f, .2f), Brass, 6, 4, 0, 0);
            }
            return b.ToMesh();
        }

        // ---- houses: w is 5 for walls, 6 for windows and 7 for roofs, as in House

        static void Panel(MeshBuffer b, Color32 color, float kind, float border, params Vector3[] at)
        {
            var n = Vector3.Cross(at[1] - at[0], at[2] - at[0]).normalized;
            Facet(b, color, (rim, y) => new(rim, y, .5f, kind), border, at, Array.ConvertAll(at, _ => n));
        }

        static void Window(MeshBuffer b, Vector3 center, Vector3 right, float wide, float high)
        {
            // The frame stands out a little from the wall, and the pane from it.
            var n = Vector3.Cross(right, Vector3.up).normalized;
            for (var i = 0; i < 2; i++)
            {
                float x = wide / 2 + (i == 0 ? .2f : 0), y = high / 2 + (i == 0 ? .2f : 0);
                var c = center + n * (.06f + i * .05f);
                foreach (var side in new[] { 1, -1 })
                {
                    var p = new[] { c - right * x - Vector3.up * y, c + right * x - Vector3.up * y, c + right * x + Vector3.up * y, c - right * x + Vector3.up * y };
                    if (side < 0) break;
                    var first = b.Points.Count;
                    foreach (var q in p) b.Add(q, n, i == 0 ? Maple : new Color32(112, 92, 84, 255), new(0, q.y, .5f, i == 0 ? 5 : 6));
                    b.Triangle(first, first + 1, first + 2); b.Triangle(first, first + 2, first + 3);
                }
            }
        }

        static Mesh Cottage(bool detail)
        {
            var b = new MeshBuffer();
            // A little wider at the eaves than on the ground.
            const float x = 3.2f, z = 4.1f, wx = 3.7f, wz = 4.5f, eave = 4.4f, ridge = 8.8f;
            for (var s = -1; s <= 1; s += 2)
            {
                Vector3 a = new(s * x, 0, -z), c = new(s * x, 0, z), d = new(s * wx, eave, wz), e = new(s * wx, eave, -wz);
                if (s > 0) Panel(b, Cream, 5, .22f, a, e, d, c); else Panel(b, Cream, 5, .22f, a, c, d, e);
                Vector3 g = new(-x, 0, s * z), h = new(x, 0, s * z), i = new(wx, eave, s * wz), j = new(0, ridge, s * wz), k = new(-wx, eave, s * wz);
                if (s > 0) Panel(b, Cream, 5, .22f, g, h, i, j, k); else Panel(b, Cream, 5, .22f, g, k, j, i, h);
                if (detail)
                {
                    foreach (var at in new[] { -2f, 1.9f }) Window(b, new(s * (x + .34f), 2.4f, at), new(0, 0, -s), 1.1f, 1.4f);
                    if (s < 0) Window(b, new(0, 2.5f, -z - .36f), Vector3.left, 1.3f, 1.5f);
                    Window(b, new(0, 5.8f, s * wz), new(s, 0, 0), .9f, 1.1f);
                }
                else foreach (var at in new[] { -2f, 1.9f }) Window(b, new(s * (x + .34f), 2.4f, at), new(0, 0, -s), 1.1f, 1.4f);

                // The roof sags in the middle, and its thick shingles overlap.
                var rows = detail ? 3 : 1;
                for (var r = 0; r < rows; r++)
                {
                    float t0 = r / (float)rows, t1 = (r + 1f) / rows;
                    Vector3 On(float t, float along, float lift)
                    {
                        var sag = 1 - along * along;
                        return new(s * Mathf.Lerp(wx + 1, 0, t), Mathf.Lerp(eave - 1.05f, ridge + .15f, t) - sag * .45f + lift, along * (wz + .9f));
                    }
                    var parts = detail ? 4 : 1;
                    for (var p = 0; p < parts; p++)
                    {
                        float a0 = p / (float)parts * 2 - 1, a1 = (p + 1f) / parts * 2 - 1, lift = .75f + (p * 7 + r * 5 + s) % 3 * .06f;
                        Vector3 p0 = On(t0 - .04f, a0, lift + .12f), p1 = On(t0 - .04f, a1, lift + .12f), p2 = On(t1, a1, lift - .1f), p3 = On(t1, a0, lift - .1f);
                        if (s > 0) Panel(b, Tile, 7, .2f, p0, p3, p2, p1); else Panel(b, Tile, 7, .2f, p0, p1, p2, p3);
                        Vector3 low = Vector3.down * .55f;
                        if (s > 0) Panel(b, Tile, 7, .08f, p0, p1, p1 + low, p0 + low); else Panel(b, Tile, 7, .08f, p0, p0 + low, p1 + low, p1);
                    }
                    for (var e2 = -1; e2 <= 1; e2 += 2)
                    {
                        Vector3 p0 = On(t0, e2, 0), p1 = On(t1, e2, 0), p2 = On(t1, e2, .72f), p3 = On(t0, e2, .8f);
                        if (s * e2 > 0) Panel(b, Maple, 5, .1f, p0, p1, p2, p3); else Panel(b, Maple, 5, .1f, p0, p3, p2, p1);
                    }
                }
            }
            // A door with a rounded top and a brass knob, and a crooked chimney.
            if (detail)
            {
                Window(b, new(0, 1.5f, z + .3f), Vector3.right, 1.6f, 2.9f);
                HouseBall(b, new(.5f, 1.5f, z + .5f), .16f, Brass);
                for (var i = 0; i < 4; i++)
                {
                    Vector3 P(int k, float y) => Quaternion.Euler(0, 45 + k * 90, 0) * Vector3.forward * (.85f - (y > 9 ? .08f : 0)) + new Vector3(1.9f + (y > 9 ? .35f : 0), y, -2.2f);
                    Panel(b, Maple, 5, .12f, P(i, 6), P(i, 10.4f), P(i + 1, 10.4f), P(i + 1, 6));
                }
                Panel(b, new(120, 92, 74, 255), 5, .1f, new(1.65f, 10.4f, -2.75f), new(1.65f, 10.4f, -1.65f), new(2.85f, 10.4f, -1.65f), new(2.85f, 10.4f, -2.75f));
            }
            return b.ToMesh();
        }

        static readonly Color32 Tile = new(222, 188, 140, 255);

        static void HouseBall(MeshBuffer b, Vector3 at, float radius, Color32 color)
        {
            var first = b.Points.Count;
            Ball(b, at, Vector3.one * radius, color, 7, 5, 0, 0);
            for (var i = first; i < b.Data.Count; i++) b.Data[i] = new(0, 3, .5f, 5);
        }

        /// A round tower with a tall pointed hat.
        static Mesh Turret(int sides, bool detail)
        {
            var b = new MeshBuffer();
            void Turned(Color32 color, float kind, int rows, Func<float, (float r, float y)> shape)
            {
                for (var j = 0; j < rows; j++)
                for (var i = 0; i < sides; i++)
                {
                    Vector3 At(int k, int row)
                    {
                        var (r, y) = shape(row / (float)rows);
                        var a = (k + (kind > 6 ? row * .5f : 0)) * 2 * Mathf.PI / sides;
                        return new(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r);
                    }
                    Vector3 p = At(i, j), q = At(i, j + 1), r2 = At(i + 1, j + 1), t = At(i + 1, j);
                    Vector3 Flat(Vector3 v) => new Vector3(v.x, kind > 6 ? 1.2f : 0, v.z).normalized;
                    Facet(b, color, (rim, y) => new(rim, y, .5f, kind), .14f, new[] { p, q, r2, t }, new[] { Flat(p), Flat(j == rows - 1 && kind > 6 ? p : q), Flat(j == rows - 1 && kind > 6 ? t : r2), Flat(t) });
                }
            }
            Turned(Cream, 5, 2, t => (Mathf.Lerp(3.1f, 3.4f, t), t * 8.6f));
            Turned(Maple, 5, 1, t => (3.75f, 8 + t * .7f));
            Turned(Tile, 7, 4, t => (4.3f * Mathf.Pow(1 - t, 1.15f), 8.5f + t * 6.4f));
            HouseBall(b, new(0, 15.1f, 0), .5f, Brass);
            for (var i = 0; i < 4; i++)
            {
                var turn = Quaternion.Euler(0, i * 90, 0);
                Window(b, turn * new Vector3(0, i == 0 ? 1.6f : 5.6f, 3.3f), turn * Vector3.right, 1.1f, i == 0 ? 3 : 1.5f);
                if (detail && i % 2 == 1) Window(b, turn * new Vector3(0, 2.4f, 3.2f), turn * Vector3.right, 1, 1.2f);
            }
            return b.ToMesh();
        }

        // ---- things on strings

        /// A shape sawn out of a board, given as points around its middle.
        static void Sawn(MeshBuffer b, Color32 color, Vector2[] shape, float near, float far, float light)
        {
            var middle = Vector2.zero;
            foreach (var p in shape) middle += p / shape.Length;
            for (var side = 0; side < 2; side++)
            {
                var (z, n) = side == 0 ? (near, Vector3.forward) : (far, Vector3.back);
                var c = b.Add(new(middle.x, middle.y, z), n, color, new(0, 0, light, 0));
                for (var i = 0; i < shape.Length; i++) b.Add(new(shape[i].x, shape[i].y, z), n, color, new(0, .75f, light, 0));
                for (var i = 0; i < shape.Length; i++) b.Triangle(c, c + 1 + i, c + 1 + (i + 1) % shape.Length);
            }
            for (var i = 0; i < shape.Length; i++)
            {
                Vector2 p = shape[i], q = shape[(i + 1) % shape.Length];
                var n = new Vector3((p + q).x / 2 - middle.x, (p + q).y / 2 - middle.y, 0).normalized;
                var k = b.Add(new(p.x, p.y, near), n, Maple, new(0, 0, light * .5f, 0));
                b.Add(new(q.x, q.y, near), n, Maple, new(0, 0, light * .5f, 0));
                b.Add(new(q.x, q.y, far), n, Maple, new(0, 0, light * .5f, 0));
                b.Add(new(p.x, p.y, far), n, Maple, new(0, 0, light * .5f, 0));
                b.Triangle(k, k + 1, k + 2); b.Triangle(k, k + 2, k + 3);
            }
        }

        static void Thread(MeshBuffer b, float x, float y, float width) => Lathe(b, new(168, 142, 116, 255), 3, new(x, 0, 0), 0, (width, y), (width, y + 260));

        /// Two layers of plywood, on two threads.
        public static Mesh PlyCloud(int seed)
        {
            var b = new MeshBuffer();
            Vector2[] Puffs(float scale, float shift)
            {
                var random = new System.Random(seed + (int)(shift * 10));
                var puffs = new (Vector2 at, float r)[5];
                for (var i = 0; i < 5; i++) puffs[i] = (new Vector2((i - 2) * 6.4f + shift, 1 + (float)random.NextDouble() * 1.5f) * scale, (4.2f + (2 - Mathf.Abs(i - 2)) * 1.3f + (float)random.NextDouble() * 1.3f) * scale);
                var points = new Vector2[72];
                for (var i = 0; i < points.Length; i++)
                {
                    var a = i * 2 * Mathf.PI / points.Length;
                    var dir = new Vector2(Mathf.Cos(a) * 1.0f, Mathf.Sin(a));
                    // The farthest any puff reaches this way from the middle.
                    var far = 1f;
                    foreach (var (at, r) in puffs)
                    {
                        var along = Vector2.Dot(at, dir);
                        var off = at.sqrMagnitude - along * along;
                        if (off < r * r) far = Mathf.Max(far, along + Mathf.Sqrt(r * r - off));
                    }
                    var p = dir * far;
                    points[i] = new(p.x, Mathf.Max(p.y, -2.2f * scale));
                }
                return points;
            }
            Sawn(b, new(176, 206, 214, 255), Puffs(1.12f, 1.6f), -1.3f, -2.3f, .35f);
            Sawn(b, new(252, 246, 232, 255), Puffs(.92f, -1.4f), 1, 0, .4f);
            Thread(b, -8, 3, .13f); Thread(b, 8, 3, .13f);
            return b.ToMesh();
        }

        public static Mesh HungStar()
        {
            var b = new MeshBuffer();
            var shape = new Vector2[10];
            for (var i = 0; i < 10; i++)
            {
                var a = (i * .2f + .5f) * Mathf.PI;
                shape[i] = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (i % 2 == 0 ? 2.5f : 1.15f);
            }
            Sawn(b, new(255, 216, 128, 255), shape, .3f, -.3f, .6f);
            Thread(b, 0, 2.3f, .08f);
            return b.ToMesh();
        }

        public static Mesh HungSun()
        {
            var b = new MeshBuffer();
            var rays = new Vector2[32];
            for (var i = 0; i < rays.Length; i++)
            {
                var a = i * 2 * Mathf.PI / rays.Length;
                rays[i] = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (i % 2 == 0 ? i % 4 == 0 ? 17 : 14 : 10.4f);
            }
            var disc = new Vector2[28];
            for (var i = 0; i < disc.Length; i++) disc[i] = new Vector2(Mathf.Cos(i * 2 * Mathf.PI / disc.Length), Mathf.Sin(i * 2 * Mathf.PI / disc.Length)) * 9;
            Sawn(b, new(240, 176, 84, 255), rays, .5f, -.9f, .5f);
            Sawn(b, new(255, 214, 118, 255), disc, 1.8f, .4f, .7f);
            // A sleepy face.
            var ink = new Color32(150, 92, 56, 255);
            for (var s = -1; s <= 1; s += 2)
            {
                for (var i = 0; i < 5; i++) Ball(b, new(s * (3.3f + (i - 2) * .55f), 1.3f - (2 - Mathf.Abs(i - 2)) * .28f, 1.9f), Vector3.one * .38f, ink, 6, 4, 0, 0);
                Ball(b, new(s * 5.2f, -1.4f, 1.8f), new(1.2f, .9f, .25f), new(236, 146, 100, 255), 10, 5, 0, 0, .5f);
            }
            for (var i = 0; i < 7; i++) Ball(b, new((i - 3) * .7f, -2.9f - (3 - Mathf.Abs(i - 3)) * .33f, 1.9f), Vector3.one * .38f, ink, 6, 4, 0, 0);
            Thread(b, 0, 13, .16f);
            return b.ToMesh();
        }

        public static Mesh HungMoon()
        {
            var b = new MeshBuffer();
            const int n = 22;
            var color = new Color32(255, 240, 200, 255);
            (Vector3 outer, Vector3 inner) At(int i, float z)
            {
                var a = Mathf.Lerp(-.72f, .72f, i / (float)n) * Mathf.PI;
                var o = new Vector2(-Mathf.Cos(a), Mathf.Sin(a)) * 11;
                // The hollow is a circle set to one side.
                var c = Mathf.Lerp(-1, 1, i / (float)n) * 2.02f;
                var h = new Vector2(3.4f - Mathf.Cos(c) * 9.3f, Mathf.Sin(c) * 9.3f);
                if (i == 0 || i == n) h = o;
                return (new(o.x, o.y, z), new(h.x, h.y, z));
            }
            for (var i = 0; i < n; i++)
                foreach (var (z, normal) in new[] { (.7f, Vector3.forward), (-.7f, Vector3.back) })
                {
                    var (p, q) = At(i, z);
                    var (r, t) = At(i + 1, z);
                    var k = b.Add(p, normal, color, new(0, .7f, .4f, 0));
                    b.Add(q, normal, color, new(0, .7f, .4f, 0)); b.Add(t, normal, color, new(0, .7f, .4f, 0)); b.Add(r, normal, color, new(0, .7f, .4f, 0));
                    b.Triangle(k, k + 1, k + 2); b.Triangle(k, k + 2, k + 3);
                }
            for (var i = 0; i < n; i++)
                foreach (var outer in new[] { true, false })
                {
                    Vector3 Pick(int j, float z) => outer ? At(j, z).outer : At(j, z).inner;
                    Vector3 p = Pick(i, .7f), q = Pick(i + 1, .7f), normal = outer ? p.normalized : -p.normalized;
                    var k = b.Add(p, normal, Maple, new(0, 0, .3f, 0));
                    b.Add(q, normal, Maple, new(0, 0, .3f, 0)); b.Add(Pick(i + 1, -.7f), normal, Maple, new(0, 0, .3f, 0)); b.Add(Pick(i, -.7f), normal, Maple, new(0, 0, .3f, 0));
                    b.Triangle(k, k + 1, k + 2); b.Triangle(k, k + 2, k + 3);
                }
            Thread(b, -4, 9.6f, .16f);
            return b.ToMesh();
        }

        /// A whale that swims through the air. The tail is apart, so that it can beat.
        public static (Mesh body, Mesh tail, Mesh fin) Whale()
        {
            Color32 back = new(96, 142, 158, 255), belly = new(244, 230, 204, 255);
            var b = new MeshBuffer();
            foreach (var under in new[] { false, true })
                Carve(b, under ? belly : back, 12, 18, 0, .2f, (u, v) =>
                {
                    // The back covers the upper part, and the belly the lower.
                    var turn = (under ? Mathf.Lerp(1.08f, 1.92f, u) : Mathf.Lerp(-.08f, 1.08f, u)) * Mathf.PI;
                    var thick = Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Pow(Mathf.Lerp(.012f, .93f, v), .62f)), .72f);
                    var z = Mathf.Lerp(13, -15, v);
                    return new Vector3(Mathf.Cos(turn) * 6 * thick, Mathf.Sin(turn) * (under ? 4.6f : 5.4f) * thick + Mathf.Max(0, -z - 4) * .16f, z);
                });
            for (var s = -1; s <= 1; s += 2)
            {
                Ball(b, new(s * 5.05f, .3f, 7.6f), new(.4f, .75f, .75f), new(48, 44, 52, 255), 9, 6, 0, 0);
                Ball(b, new(s * 5.35f, .6f, 7.8f), new(.15f, .24f, .24f), Cream, 6, 4, 0, 0);
            }
            Lathe(b, Brass, 9, new(0, 5.1f, 2), 0, (.9f, 0), (.9f, .7f), (.5f, .7f));
            var tail = new MeshBuffer();
            Carve(tail, back, 8, 4, 0, .2f, (u, v) => new Vector3(Mathf.Cos(u * 2 * Mathf.PI) * Mathf.Lerp(1.7f, .7f, v), Mathf.Sin(u * 2 * Mathf.PI) * Mathf.Lerp(1.6f, .5f, v), -v * 5));
            for (var s = -1; s <= 1; s += 2)
                Carve(tail, back, 8, 5, 0, .2f, (u, v) =>
                {
                    var wide = Mathf.Sin(Mathf.PI * Mathf.Lerp(.18f, 1, v)) * 1.9f;
                    return new Vector3(s * (.2f + v * 6.5f), Mathf.Sin(u * 2 * Mathf.PI) * .45f * (1 - v * .6f), -5 - v * v * 3.4f + Mathf.Cos(u * 2 * Mathf.PI) * wide);
                });
            var fin = new MeshBuffer();
            Carve(fin, back, 8, 4, 0, .2f, (u, v) => new Vector3(v * 7, Mathf.Sin(u * 2 * Mathf.PI) * .4f, -v * v * 3 + Mathf.Cos(u * 2 * Mathf.PI) * Mathf.Sin(Mathf.PI * Mathf.Lerp(.25f, 1, v)) * 1.8f));
            return (b.ToMesh(), tail.ToMesh(), fin.ToMesh());
        }

        /// A block of wood on four wheels.
        public static Mesh ToyCar(Color32 paint)
        {
            var b = new MeshBuffer();
            Loaf(b, paint, .45f, 1.35f, 1, 2.1f, .1f);
            Loaf(b, paint, 1.35f, 2.15f, .85f, 1.05f, .16f);
            foreach (var x in new[] { -1f, 1f })
            {
                foreach (var z in new[] { -1.3f, 1.3f })
                {
                    Ball(b, new(x, .55f, z), new(.22f, .55f, .55f), Maple, 12, 6, 0, 0);
                    Ball(b, new(x * 1.18f, .55f, z), new(.1f, .16f, .16f), Brass, 6, 4, 0, 0);
                }
                Ball(b, new(x * .6f, .95f, 2.05f), new(.24f, .24f, .14f), new(255, 240, 200, 255), 7, 5, 0, 0, 1);
                Ball(b, new(x * .8f, 1.7f, .1f), new(.08f, .28f, .55f), Cream, 8, 5, 0, 0);
            }
            return b.ToMesh();
        }

        /// Sticks out behind a toy car, and turns around its own length.
        public static Mesh Key()
        {
            var b = new MeshBuffer();
            for (var i = 0; i < 4; i++) Ball(b, new(0, 0, -i * .28f), new(.13f, .13f, .2f), Brass, 7, 4, 0, 0);
            for (var s = -1; s <= 1; s += 2)
                for (var i = 0; i < 12; i++)
                {
                    var a = i * Mathf.PI / 6;
                    Ball(b, new(s * .62f + Mathf.Cos(a) * .42f, Mathf.Sin(a) * .5f, -1.1f), new(.15f, .15f, .12f), Brass, 6, 4, 0, 0);
                }
            return b.ToMesh();
        }
    }
}
