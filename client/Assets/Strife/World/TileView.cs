using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Strife.World
{
    /// The scenery of one map tile.
    public class TileView : MonoBehaviour
    {
        const int Batch = 500;
        const float PlantRange = 2600;

        readonly List<Mesh> made = new();
        readonly List<(Mesh mesh, Matrix4x4[] local, Matrix4x4[] world)> plants = new();
        RenderParams plantParams;

        public void Show(TileMesher tile, Material ground, Material buildings, Material water, Material plant, Mesh[] plantMeshes)
        {
            Part("Ground", tile.Ground, ground, ShadowCastingMode.Off);
            Part("Buildings", tile.Buildings, buildings, ShadowCastingMode.On);
            Part("Water", tile.Water, water, ShadowCastingMode.Off);
            plantParams = new RenderParams(plant) { shadowCastingMode = ShadowCastingMode.On, receiveShadows = true };
            for (var kind = 0; kind < plantMeshes.Length; kind++)
            {
                var all = tile.Plants.FindAll(p => (int)p.kind == kind);
                for (var from = 0; from < all.Count; from += Batch)
                {
                    var local = all.GetRange(from, Mathf.Min(Batch, all.Count - from))
                        .ConvertAll(p => Matrix4x4.TRS(p.at, Quaternion.Euler(0, p.turn, 0), Vector3.one * p.size)).ToArray();
                    plants.Add((plantMeshes[kind], local, new Matrix4x4[local.Length]));
                }
            }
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
            var toWorld = transform.localToWorldMatrix;
            foreach (var (_, local, world) in plants)
                for (var i = 0; i < local.Length; i++) world[i] = toWorld * local[i];
            var size = 1300 * scale;
            plantParams.worldBounds = new Bounds(transform.TransformPoint(new Vector3(size / 2, 0, -size / 2)), new Vector3(size, 100, size));
        }

        void Update()
        {
            var cam = Camera.main;
            if (cam == null || plantParams.worldBounds.SqrDistance(cam.transform.position) > PlantRange * PlantRange) return;
            foreach (var (mesh, _, world) in plants) Graphics.RenderMeshInstanced(plantParams, mesh, 0, world);
        }

        void OnDestroy()
        {
            foreach (var mesh in made) Destroy(mesh);
        }
    }
}
