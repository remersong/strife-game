using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Strife.World
{
    /// Things that move by themselves around the player: cars, boats and birds.
    public class Life : MonoBehaviour
    {
        const int Cars = 46, Birds = 18;
        const float Range = 620;

        public MiniatureMap Look;
        public Transform Around;

        class Car { public TileView tile; public List<Vector3> line; public float half, at, speed, age; public int paint; public bool back; public Vector3 facing; }

        static readonly Color32[] Paints = { new(238, 236, 230, 255), new(120, 164, 196, 255), new(226, 128, 100, 255), new(240, 200, 110, 255), new(134, 178, 158, 255), new(96, 100, 112, 255) };

        readonly List<Car> cars = new();
        readonly List<Matrix4x4>[] batches = new List<Matrix4x4>[Paints.Length];
        readonly List<Matrix4x4> beams = new(), boats = new(), birds = new();
        Mesh[] carMeshes;
        Mesh swan, bird;

        void Start()
        {
            carMeshes = System.Array.ConvertAll(Paints, Models.Car);
            for (var i = 0; i < batches.Length; i++) batches[i] = new();
            (swan, bird) = (Models.Swan(), Models.Bird());
        }

        void Update()
        {
            if (Horizon.Overview > .6f || TileView.All.Count == 0) return;
            Drive();
            Row();
            Fly();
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
                beams.Add(m * Matrix4x4.TRS(new(0, .25f, 7), Quaternion.identity, new(2.6f, 1, 5.5f)));
            }
            for (var i = 0; i < batches.Length; i++) Draw(carMeshes[i], batches[i], Look.PieceMaterial, true);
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
                for (var i = 0; tile.Moorings != null && i < tile.Moorings.Count; i++)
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
                float t = Time.time * .11f + flock * 2.2f, r = 120 + flock * 70;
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
