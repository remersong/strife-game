using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Strife.World
{
    /// Things that move by themselves around the player: cars, boats and birds.
    public class Life : MonoBehaviour
    {
        static int Cars => Style.Craft ? 10 : Style.Board ? 24 : 46;
        static int Birds => Style.Craft ? 14 : Style.Board ? 30 : 18;
        const float Range = 620;

        public MiniatureMap Look;
        public Transform Around;

        class Car { public TileView tile; public List<Vector3> line; public float half, at, speed, age; public int paint; public bool back; public Vector3 facing; }

        static readonly Color32[] Paints = { new(238, 236, 230, 255), new(120, 164, 196, 255), new(226, 128, 100, 255), new(240, 200, 110, 255), new(134, 178, 158, 255), new(96, 100, 112, 255) };

        readonly List<Car> cars = new();
        readonly List<Matrix4x4>[] batches = new List<Matrix4x4>[Paints.Length];
        readonly List<Matrix4x4> beams = new(), boats = new(), birds = new();
        Mesh[] carMeshes;
        Mesh swan, bird, cloud, drop;
        Mesh[] balloons, clouds3;
        Mesh star, sun, moon, key, whale, tail, fin;
        readonly List<Matrix4x4> stars = new(), keys = new();
        readonly List<Matrix4x4> one = new(), clouds = new(), drops = new();

        void Start()
        {
            carMeshes = System.Array.ConvertAll(Paints, p => Style.Craft ? Models.ToyCar(p) : Models.Car(p));
            for (var i = 0; i < batches.Length; i++) batches[i] = new();
            (swan, bird) = (Models.Swan(), Models.Bird());
            if (!Style.Board) return;
            if (Style.Craft)
            {
                clouds3 = new[] { Models.PlyCloud(1), Models.PlyCloud(5), Models.PlyCloud(9) };
                (star, sun, moon, key) = (Models.HungStar(), Models.HungSun(), Models.HungMoon(), Models.Key());
                (whale, tail, fin) = Models.Whale();
            }
            (cloud, drop) = (Models.Cloud(), Models.Drop());
            balloons = new[] { Models.Balloon(new(222, 104, 88, 255)), Models.Balloon(new(92, 150, 204, 255)), Models.Balloon(new(240, 188, 84, 255)) };
        }

        void Update()
        {
            if (Horizon.Overview > .4f || TileView.All.Count == 0) return;
            Drive();
            Row();
            Fly();
            if (!Style.Board) return;
            if (Style.Craft) Hang();
            Drift();
            Spray();
        }

        // ---- only on the board

        /// Balloons and cotton clouds, always far enough out to stay off the player.
        void Drift()
        {
            Vector3 Ring(float angle, float far, float high) => Horizon.Bend(Around.position + new Vector3(Mathf.Cos(angle) * far, 0, Mathf.Sin(angle) * far)) + Vector3.up * high;
            for (var i = 0; i < balloons.Length; i++)
            {
                one.Clear();
                var t = Time.time;
                one.Add(Matrix4x4.TRS(Ring(i * 2.1f + 1.2f + t * .006f, 330 + i * 70, 62 + i * 14 + 4 * Mathf.Sin(t * .3f + i)), Quaternion.Euler(2 * Mathf.Sin(t * .5f + i), t * 4 + i * 70, 0), Vector3.one * 2.1f));
                Draw(balloons[i], one, Look.PieceMaterial, true);
            }
            if (Style.Craft) return;
            clouds.Clear();
            for (var i = 0; i < 9; i++)
            {
                var angle = i * .7f + Time.time * .004f;
                clouds.Add(Matrix4x4.TRS(Ring(angle, 460 + i * 37 % 150, 88 + i * 29 % 46), Quaternion.Euler(0, -angle * Mathf.Rad2Deg + 90, 0), Vector3.one * (1.3f + i % 3 * .35f)));
            }
            Draw(cloud, clouds, Look.PieceMaterial, false);
        }

        /// The sky of the toy theater, where everything is on strings, and a whale.
        void Hang()
        {
            var t = Time.time;
            var night = Shader.GetGlobalFloat("_Night");
            // Facing the player, and swinging a little from high above.
            Matrix4x4 Hung(float bearing, float far, float high, float size, float seed)
            {
                var way = Quaternion.Euler(0, bearing, 0) * Vector3.forward;
                var at = Around.position + way * far + Vector3.up * high;
                return Matrix4x4.TRS(at, Quaternion.LookRotation(-way) * Quaternion.Euler(1.5f * Mathf.Sin(t * .6f + seed), 7 * Mathf.Sin(t * .23f + seed * 2), 2.2f * Mathf.Sin(t * .47f + seed * 3)), Vector3.one * size);
            }
            for (var k = 0; k < clouds3.Length; k++)
            {
                clouds.Clear();
                for (var i = k; i < 12; i += 3) clouds.Add(Hung(i * 30 + 11 + t * .12f, 400 + i * 53 % 130, 52 + i * 31 % 44, 1.15f + i * 7 % 5 * .1f, i));
                Draw(clouds3[k], clouds, Look.PieceMaterial, false);
            }
            // The sun and moon take turns being lowered in, on the side the light comes from.
            var light = Sky.Light;
            var side = Mathf.Atan2(light.x, light.z) * Mathf.Rad2Deg;
            void One(Mesh mesh, Matrix4x4 at) { one.Clear(); one.Add(at); Draw(mesh, one, Look.PieceMaterial, false); }
            var up = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.35f, .75f, night));
            if (up < .99f) One(sun, Hung(side, 470, 60 + up * 200, 1.6f, 4));
            if (up > .01f) One(moon, Hung(side, 470, 60 + (1 - up) * 200, 1.8f, 7));
            if (night > .1f)
            {
                stars.Clear();
                for (var i = 0; i < 64; i++)
                    stars.Add(Hung(i * 137.5f, 330 + i * 71 % 230, 30 + i * 43 % 62 + (1 - Mathf.SmoothStep(0, 1, night * 1.6f - i % 8 * .08f)) * 160, .8f + i % 4 * .25f, i));
                Draw(star, stars, Look.PieceMaterial, false);
            }

            var angle = t * .017f + .9f;
            var swim = Around.position + new Vector3(Mathf.Sin(angle) * 360, 56 + 8 * Mathf.Sin(t * .21f), Mathf.Cos(angle) * 360);
            var body = Matrix4x4.TRS(swim, Quaternion.LookRotation(new(Mathf.Cos(angle), .09f * Mathf.Cos(t * .21f), -Mathf.Sin(angle))) * Quaternion.Euler(0, 0, 5 * Mathf.Sin(t * .4f)), Vector3.one * 1.75f);
            var beat = Mathf.Sin(t * 1.15f);
            One(whale, body);
            One(tail, body * Matrix4x4.TRS(new(0, 1.8f, -14.2f), Quaternion.Euler(16 * beat, 0, 0), Vector3.one));
            one.Clear();
            for (var s = 0; s < 2; s++)
                one.Add(body * Matrix4x4.TRS(new(s == 0 ? 4.6f : -4.6f, -2.2f, 3.5f), Quaternion.Euler(0, s * 180, -14 + 13 * Mathf.Sin(t * 1.15f + 1)), new(1, 1, s == 0 ? 1 : -1)));
            Draw(fin, one, Look.PieceMaterial, false);
        }

        /// A fountain on the nearest lake.
        void Spray()
        {
            var (best, at) = (800f * 800, default(Vector3));
            foreach (var tile in TileView.All)
                if (tile.Moorings is { Count: > 0 })
                {
                    var p = tile.transform.TransformPoint(tile.Moorings[0]);
                    if ((p - Around.position).sqrMagnitude < best) (best, at) = ((p - Around.position).sqrMagnitude, p);
                }
            if (at == default) return;
            drops.Clear();
            for (var i = 0; i < 330; i++)
            {
                var ring = i % 3;
                float Luck(int k) => Mathf.Repeat(Mathf.Sin(i * 12.9898f + k * 78.233f) * 43758.55f, 1);
                var life = Mathf.Repeat(Time.time * (.42f + ring * .06f) + Luck(1), 1);
                // The outer rings are made of separate jets, the middle one is a plume.
                float angle = ring == 0 ? Luck(2) * 6.283f : (Mathf.Floor(Luck(2) * 10) + .5f * ring) * .6283f, far = (1 + ring * 4.2f) * life * 1.6f, high = (24 - ring * 6.5f) * 4 * life * (1 - life) * .8f;
                drops.Add(Matrix4x4.TRS(at + new Vector3(Mathf.Cos(angle) * far, high, Mathf.Sin(angle) * far), Quaternion.identity, Vector3.one * Mathf.Lerp(.75f, .3f, life)));
            }
            Draw(drop, drops, Look.PieceMaterial, false);
        }

        void Draw(Mesh mesh, List<Matrix4x4> at, Material material, bool shadow)
        {
            if (at.Count == 0) return;
            var draw = new RenderParams(material)
            {
                worldBounds = new Bounds(Around.position, new Vector3(Range * 3, 700, Range * 3)), receiveShadows = true,
                shadowCastingMode = shadow ? ShadowCastingMode.On : ShadowCastingMode.Off,
            };
            Graphics.RenderMeshInstanced(draw, mesh, 0, at);
        }

        // ---- cars

        void Drive()
        {
            foreach (var b in batches) b.Clear();
            beams.Clear();
            keys.Clear();
            for (var tries = 0; cars.Count < Cars && tries < 4; tries++) Spawn();
            for (var i = cars.Count - 1; i >= 0; i--)
            {
                var c = cars[i];
                c.age += Time.deltaTime;
                c.at += c.speed * Time.deltaTime / Mathf.Max(.01f, c.tile == null ? 1 : c.tile.transform.lossyScale.x);
                if (c.tile == null || !Along(c, out var spot, out var facing) && !Turn(c, out spot, out facing))
                {
                    cars.RemoveAt(i);
                    continue;
                }
                var world = c.tile.transform.TransformPoint(spot);
                if ((world - Around.position).sqrMagnitude > Range * Range * 1.3f)
                {
                    cars.RemoveAt(i);
                    continue;
                }
                c.facing = c.facing == default ? facing : Vector3.Slerp(c.facing, facing, 1 - Mathf.Exp(-7 * Time.deltaTime));
                var turn = Quaternion.LookRotation(c.facing);
                world += turn * Vector3.right * Mathf.Min(c.half * .45f, 3.4f) * 1.2f;
                // A little larger than life, like everything on a game board.
                var m = Matrix4x4.TRS(world, turn, Vector3.one * 1.75f * Mathf.SmoothStep(0, 1, c.age));
                batches[c.paint].Add(m);
                if (Style.Craft) keys.Add(m * Matrix4x4.TRS(new(0, 1.05f, -2.1f), Quaternion.Euler(0, 0, c.age * 150), Vector3.one * 1.3f));
                beams.Add(m * Matrix4x4.TRS(new(0, .25f, 7), Quaternion.identity, new(2.6f, 1, 5.5f)));
            }
            for (var i = 0; i < batches.Length; i++) Draw(carMeshes[i], batches[i], Look.PieceMaterial, true);
            if (Style.Craft) Draw(key, keys, Look.PieceMaterial, false);
            if (Shader.GetGlobalFloat("_Night") > .05f) Draw(Look.Patch, beams, Look.GlowMaterial, false);
        }

        void Spawn()
        {
            var tile = TileView.All[Random.Range(0, TileView.All.Count)];
            if (tile.Streets == null || tile.Streets.Count == 0) return;
            var (line, half) = tile.Streets[Random.Range(0, tile.Streets.Count)];
            if (line.Count < 2) return;
            var car = new Car { tile = tile, line = line, half = half, speed = Random.Range(7f, 11f) + half * .6f, paint = Random.Range(0, Paints.Length), back = Random.value < .5f };
            var length = 0f;
            for (var i = 1; i < line.Count; i++) length += (line[i] - line[i - 1]).magnitude;
            car.at = Random.value * length;
            if (Along(car, out var spot, out _) && (tile.transform.TransformPoint(spot) - Around.position).sqrMagnitude < Range * Range) cars.Add(car);
        }

        static bool Along(Car c, out Vector3 spot, out Vector3 facing)
        {
            var left = c.at;
            for (var i = 1; i < c.line.Count; i++)
            {
                var (a, b) = c.back ? (c.line[^i], c.line[^(i + 1)]) : (c.line[i - 1], c.line[i]);
                var length = (b - a).magnitude;
                if (left <= length && length > .01f)
                {
                    (spot, facing) = (Vector3.Lerp(a, b, left / length), (b - a) / length);
                    return true;
                }
                left -= length;
            }
            (spot, facing) = (default, Vector3.forward);
            return false;
        }

        /// At the end of a street, carries on along another that starts there.
        static bool Turn(Car c, out Vector3 spot, out Vector3 facing)
        {
            var end = c.back ? c.line[0] : c.line[^1];
            var from = Random.Range(0, c.tile.Streets.Count);
            for (var i = 0; i < c.tile.Streets.Count; i++)
            {
                var (line, half) = c.tile.Streets[(from + i) % c.tile.Streets.Count];
                if (line == c.line || line.Count < 2) continue;
                bool first = (line[0] - end).sqrMagnitude < 9, last = (line[^1] - end).sqrMagnitude < 9;
                if (!first && !last) continue;
                (c.line, c.half, c.back, c.at) = (line, half, !first, 0);
                return Along(c, out spot, out facing);
            }
            (spot, facing) = (default, default);
            return false;
        }

        // ---- boats and birds

        void Row()
        {
            boats.Clear();
            foreach (var tile in TileView.All)
                for (var i = Style.Board ? 1 : 0; tile.Moorings != null && i < tile.Moorings.Count; i++) // the first is for the fountain
                {
                    float t = Time.time * .045f * (i % 2 * 2 - 1) + i * 2.1f, r = 9 + i % 3 * 5;
                    var at = tile.transform.TransformPoint(tile.Moorings[i]) + new Vector3(Mathf.Cos(t), 0, Mathf.Sin(t)) * r;
                    if ((at - Around.position).sqrMagnitude > 900 * 900) continue;
                    at.y += .12f * Mathf.Sin(Time.time * 1.4f + i);
                    var ahead = new Vector3(-Mathf.Sin(t), 0, Mathf.Cos(t)) * (i % 2 * 2 - 1);
                    boats.Add(Matrix4x4.TRS(at, Quaternion.LookRotation(ahead) * Quaternion.Euler(0, 0, 2.5f * Mathf.Sin(Time.time + i * 2)), Vector3.one * 2.1f));
                }
            Draw(swan, boats, Look.PieceMaterial, true);
        }

        void Fly()
        {
            birds.Clear();
            if (Shader.GetGlobalFloat("_Night") > .6f) return;
            for (var i = 0; i < Birds; i++)
            {
                var flock = i / 6;
                float t = Time.time * .11f + flock * 2.2f, r = 120 + flock * (Style.Board ? 45 : 70);
                // Never between the camera and the player.
                if (Style.Craft) r += Mathf.Clamp(Horizon.Distance, 180, 320) + 20;
                var middle = Around.position + new Vector3(Mathf.Sin(flock * 2.4f + Time.time * .013f), 0, Mathf.Cos(flock * 1.7f + Time.time * .017f)) * 90;
                var ahead = new Vector3(-Mathf.Sin(t), 0, Mathf.Cos(t));
                var side = new Vector3(Mathf.Cos(t), 0, Mathf.Sin(t));
                var place = i % 6;
                var at = middle + side * (r + (place + 1) / 2 * (place % 2 * 2 - 1) * 5) - ahead * ((place + 1) / 2 * 5) + Vector3.up * (46 + flock * 12 + Mathf.Sin(Time.time * .7f + i) * 2);
                var beat = Mathf.Sin(Time.time * 7 + i * 1.3f) * Mathf.Clamp01(Mathf.Sin(Time.time * .5f + flock * 2) + .7f);
                birds.Add(Matrix4x4.TRS(at, Quaternion.LookRotation(ahead) * Quaternion.Euler(0, 0, -14), new Vector3(2.4f, 2.4f * (beat * .9f + .25f), 2.4f)));
            }
            Draw(bird, birds, Look.PieceMaterial, false);
        }
    }
}
