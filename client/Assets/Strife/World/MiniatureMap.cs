using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using Mapbox.BaseModule.Data.DataFetchers;
using Mapbox.BaseModule.Data.Interfaces;
using Mapbox.BaseModule.Data.Tasks;
using Mapbox.BaseModule.Data.Tiles;
using Mapbox.BaseModule.Map;
using Mapbox.BaseModule.Unity;
using Mapbox.BaseModule.Utilities;
using Mapbox.VectorModule;
using Mapbox.VectorModule.MeshGeneration;
using Mapbox.BaseModule.Data;
using Mapbox.VectorTile;
using UnityEngine;

namespace Strife.World
{
    /// Draws the map as a miniature. The Mapbox SDK chooses, downloads and
    /// caches the raw tiles; everything visible is ours.
    public class MiniatureMap : ModuleConstructorScript
    {
        public Material GroundMaterial, BuildingMaterial, WaterMaterial, PlantMaterial, PieceMaterial, GlowMaterial;
        public VectorModuleSettings Settings = new();
        public Models.Look[] Props { get; private set; }
        public Mesh Patch { get; private set; }
        public Mesh LampGlow { get; private set; }

        public override ILayerModule ModuleImplementation { get; protected set; }

        public override ILayerModule ConstructModule(MapService service, IMapInformation map, UnityContext context)
        {
            Props = Models.Props(Style.Board, Style.Craft);
            Patch = Models.Patch();
            LampGlow = Models.Patch(12, new Vector3(0, .3f, 1));
            Settings.DataSettings.TilesetId = MapboxDefaultVector.GetParameters(VectorSourceType.MapboxStreetsV8).Id;
            return ModuleImplementation = new Module(this, map, service.GetVectorSource(Settings.DataSettings), context);
        }

        float risen;

        void Update()
        {
            // The board is set up around the player when the map first appears.
            if (!Style.Board || TileView.All.Count == 0) return;
            risen = Mathf.Min(1, risen + Mathf.Min(Time.deltaTime, .05f) / 3.5f);
            Style.Rise(Mathf.Lerp(800, 12000, Horizon.Overview) * risen * risen);
        }

        public override void OnDestroy() => ModuleImplementation?.OnDestroy();

        class Module : VectorLayerModule
        {
            readonly MiniatureMap owner;
            readonly Tiles tiles;

            public Module(MiniatureMap owner, IMapInformation map, Source<VectorData> source, UnityContext context)
                : this(owner, map, source, context, new Tiles(owner, map, context)) { }

            Module(MiniatureMap owner, IMapInformation map, Source<VectorData> source, UnityContext context, Tiles tiles)
                : base(map, source, context, new() { ["miniature"] = new() { tiles } }, owner.Settings) =>
                (this.owner, this.tiles) = (owner, tiles);

            protected override void MeshGeneration(VectorData data, Action<MeshGenerationTaskResult> done)
            {
                if (data.Data == null) done(new(TaskResultType.Success));
                else
                {
                    _activeTasks[data.TileId] = new List<TaskWrapper>(); // marks the tile as being worked on
                    owner.StartCoroutine(Make(data, done));
                }
            }

            IEnumerator Make(VectorData data, Action<MeshGenerationTaskResult> done)
            {
                var id = data.TileId;
                var (board, craft) = (Style.Board, Style.Craft);
                var work = Task.Run(() =>
                {
                    var latitude = 180 / Math.PI * Math.Atan(Math.Sinh(Math.PI * (1 - 2 * (id.Y + .5) / (1 << id.Z))));
                    var mesher = new TileMesher((float)(40075016.68557849 / (1 << id.Z)), (float)(1 / Math.Cos(latitude * Math.PI / 180)), latitude, id.X * 73856093 ^ id.Y * 19349663, board, craft);
                    mesher.Build(new Mapbox.VectorTile.VectorTile(Compression.Decompress(data.Data)));
                    return mesher;
                });
                while (!work.IsCompleted) yield return null;
                _activeTasks.Remove(id);
                if (!_isActive) yield break;
                if (work.IsFaulted)
                {
                    Debug.LogException(work.Exception);
                    done(new(TaskResultType.MeshGenerationFailure));
                    yield break;
                }
                tiles.Add(id, work.Result);
                done(new(TaskResultType.Success));
            }
        }

        /// Keeps finished tiles in place, and shows or removes them when told.
        class Tiles : IVectorLayerVisualizer
        {
            readonly MiniatureMap owner;
            readonly IMapInformation map;
            readonly UnityContext context;
            readonly Dictionary<CanonicalTileId, TileView> views = new();

            public Tiles(MiniatureMap owner, IMapInformation map, UnityContext context) => (this.owner, this.map, this.context) = (owner, map, context);

            public void Add(CanonicalTileId id, TileMesher mesher)
            {
                UnregisterTile(id);
                var view = new GameObject($"Tile {id}").AddComponent<TileView>();
                view.transform.SetParent(context.MapRoot, false);
                view.Show(mesher, 40075016.68557849f / (1 << id.Z), owner);
                views[id] = view;
                UpdateForView(id, map);
            }

            public void UpdateForView(CanonicalTileId id, IMapInformation info)
            {
                if (!views.TryGetValue(id, out var view)) return;
                info.PositionObjectFor(id, out var position, out var scale);
                view.Place(position, scale.x * (1 << id.Z) / 40075016.68557849f);
            }

            public void UnregisterTile(CanonicalTileId id)
            {
                if (!views.Remove(id, out var view) || view == null) return;
                Destroy(view.gameObject);
            }

            public void SetActive(CanonicalTileId id, bool active, IMapInformation info)
            {
                if (views.TryGetValue(id, out var view) && view.gameObject.activeSelf != active) view.gameObject.SetActive(active);
            }

            public void OnDestroy() { }
            public bool ContainsVisualFor(CanonicalTileId id) => views.ContainsKey(id);
            public string VectorLayerName => "miniature";
            public bool Active { get; set; } = true;
            public IEnumerator Initialize() { yield break; }
            public Dictionary<int, ModifierStack> GetModStacks => null;
            public void AddModifierStack(List<ModifierStack> stack) { }
            public Dictionary<int, HashSet<MeshData>> CreateMesh(CanonicalTileId id, VectorTileLayer layer) => null;
            public List<GameObject> CreateGo(CanonicalTileId id, Dictionary<int, HashSet<MeshData>> data) => null;
        }
    }
}
