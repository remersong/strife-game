using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Strife.World
{
    /// The scenery of one map tile.
    public class TileView : MonoBehaviour
    {
        const int Side = 10; // props are kept in this many squares each way, so only those in sight are drawn
        const int Batch = 500;

        public static bool ShowPlants = true;
        static readonly List<Vector3> sites = new();
        static float siteReach;

        /// Whether a spot belongs to the board being played on, if there is one. Seen from
        /// high above, the small scenery outside of it is left out: it costs a lot to draw
        /// and is smaller than a dot.
        public static Func<Vector3, bool> InPlay;

        static bool Wanted(Bounds b)
        {
            if (InPlay(b.center)) return true;
            for (var x = -1; x <= 1; x++)
            for (var z = -1; z <= 1; z++)
                if (InPlay(b.center + new Vector3(x * b.extents.x, 0, z * b.extents.z))) return true;
            return false;
        }

        /// Keeps the given spots clear, so nothing grows through a landmark.
        public static void KeepClear(IEnumerable<Vector3> spots, float reach)
        {
            sites.Clear();
            sites.AddRange(spots);
            siteReach = reach;
            foreach (var view in All)
                foreach (var g in view.groups) g.placed = false;
        }

        static bool Taken(Vector3 at)
        {
            foreach (var s in sites)
                if ((s.x - at.x) * (s.x - at.x) + (s.z - at.z) * (s.z - at.z) < siteReach * siteReach) return true;
            return false;
        }

        public static readonly List<TileView> All = new();

        class Group { public Prop kind; public Vector3 center; public Matrix4x4[] local, world; public Bounds bounds; public bool placed; }

        static readonly Plane[] planes = new Plane[6];
        readonly List<Mesh> made = new();
        readonly List<Group> groups = new();
        List<List<Vector2>> solids;
        MiniatureMap look;
        float width;

        public List<(List<Vector3> line, float half)> Streets { get; private set; }
        public List<Vector3> Moorings { get; private set; }

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        public void Show(TileMesher tile, float size, MiniatureMap from)
        {
            (look, width, Streets, Moorings) = (from, size, tile.Streets, tile.Moorings);
            solids = tile.Solids;
            Part("Ground", tile.Ground, look.GroundMaterial, ShadowCastingMode.Off);
            Part("Buildings", tile.Buildings, look.BuildingMaterial, ShadowCastingMode.On);
            Part("Water", tile.Water, look.WaterMaterial, ShadowCastingMode.Off);

            var sorted = new Dictionary<int, List<Matrix4x4>>();
            foreach (var p in tile.Props)
            {
                int x = Mathf.Clamp((int)(p.at.x / size * Side), 0, Side - 1), y = Mathf.Clamp((int)(-p.at.z / size * Side), 0, Side - 1);
                var key = ((int)p.kind * Side + y) * Side + x;
                if (!sorted.TryGetValue(key, out var list)) sorted[key] = list = new();
                list.Add(Matrix4x4.TRS(p.at, Quaternion.Euler(0, p.turn, 0), Vector3.one * p.size));
            }
            foreach (var (key, list) in sorted)
                for (var i = 0; i < list.Count; i += Batch)
                {
                    var local = list.GetRange(i, Mathf.Min(Batch, list.Count - i)).ToArray();
                    groups.Add(new Group
                    {
                        kind = (Prop)(key / (Side * Side)), local = local, world = new Matrix4x4[local.Length],
                        center = new Vector3(key % Side + .5f, 0, -(key / Side % Side) - .5f) * size / Side,
                    });
                }
        }

        /// Whether a spot is on water or under a large building.
        public static bool Solid(Vector3 at)
        {
            foreach (var view in All)
            {
                if (view.solids == null) continue;
                var q = view.transform.InverseTransformPoint(at);
                if (q.x < 0 || q.z > 0 || q.x > view.width || q.z < -view.width) continue;
                foreach (var ring in view.solids)
                {
                    var inside = false;
                    for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
                        if (ring[i].y > q.z != ring[j].y > q.z && q.x < (ring[j].x - ring[i].x) * (q.z - ring[i].y) / (ring[j].y - ring[i].y) + ring[i].x) inside = !inside;
                    if (inside) return true;
                }
            }
            return false;
        }

        void Part(string label, MeshBuffer buffer, Material material, ShadowCastingMode shadows)
        {
            if (buffer.Triangles.Count == 0) return;
            var part = new GameObject(label);
            part.transform.SetParent(transform, false);
            var mesh = buffer.ToMesh();
            made.Add(mesh);
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = part.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = shadows;
        }

        public void Place(Vector3 position, float scale)
        {
            transform.localPosition = position;
            transform.localScale = Vector3.one * scale;
            var square = width / Side * scale;
            foreach (var g in groups)
            {
                g.placed = false;
                g.bounds = new Bounds(transform.TransformPoint(g.center) + Vector3.down * 120, new Vector3(square + 12, 300, square + 12));
            }
        }

        void Update()
        {
            if (!ShowPlants || Horizon.Camera == null) return;
            if (Style.Craft && Horizon.Overview > .8f) return; // folded flat by now
            var eye = Horizon.Camera.transform.position;
            var reach = 560 + Horizon.Distance * 1.9f;
            GeometryUtility.CalculateFrustumPlanes(Horizon.Camera, planes);
            var night = Shader.GetGlobalFloat("_Night");
            var sparse = InPlay != null && Horizon.Overview > .6f;
            foreach (var g in groups)
            {
                var kind = look.Props[(int)g.kind];
                var away = Mathf.Sqrt(g.bounds.SqrDistance(eye));
                var near = away < kind.nearRange;
                var mesh = near ? kind.near : kind.far;
                if (mesh == null || !near && away > reach * kind.farRange) continue;
                // Sending things to be drawn costs time even if they turn out to be out of sight.
                var seen = GeometryUtility.TestPlanesAABB(planes, g.bounds);
                if (!seen && !(kind.shadow && away < 160)) continue;
                if (sparse && !Wanted(g.bounds)) continue;
                if (!g.placed)
                {
                    var toWorld = transform.localToWorldMatrix;
                    for (var i = 0; i < g.local.Length; i++) 
                    {
                        g.world[i] = toWorld * g.local[i];
                        // Shrunk to nothing, but kept in its place.
                        if (Taken(g.world[i].GetColumn(3))) g.world[i] *= Matrix4x4.Scale(Vector3.one * .0001f);
                    }
                    g.placed = true;
                }
                if (seen) Graphics.RenderMeshInstanced(new RenderParams(kind.house ? look.BuildingMaterial : kind.leafy ? look.PlantMaterial : look.PieceMaterial) { worldBounds = g.bounds, receiveShadows = true, shadowCastingMode = ShadowCastingMode.Off }, mesh, 0, g.world);
                // The simple shape is plenty for a shadow.
                if (kind.shadow && away < 480)
                    Graphics.RenderMeshInstanced(new RenderParams(kind.house ? look.BuildingMaterial : look.PlantMaterial) { worldBounds = g.bounds, shadowCastingMode = ShadowCastingMode.ShadowsOnly }, kind.far, 0, g.world);
                if (g.kind == Prop.Lamp && night > .05f)
                    Graphics.RenderMeshInstanced(new RenderParams(look.GlowMaterial) { worldBounds = g.bounds }, look.LampGlow, 0, g.world);
            }
        }

        void OnDestroy()
        {
            foreach (var mesh in made) Destroy(mesh);
        }
    }
}
