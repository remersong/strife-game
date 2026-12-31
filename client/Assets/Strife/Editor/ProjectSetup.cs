using System;
using System.IO;
using System.Linq;
using Mapbox.BaseModule.Data.Interfaces;
using Mapbox.Example.Scripts.Map;
using Mapbox.Example.Scripts.ModuleBehaviours;
using Strife.World;
using Mapbox.LocationModule;
using Mapbox.LocationModule.Helpers;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Rendering;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace Strife.Editor
{
    /// Builds the scene and settings from code, so they can be recreated and
    /// reviewed as text. Run Copy, then Setup, then Build.
    public static class ProjectSetup
    {
        const string Sample = "Assets/MapboxSample", Own = "Assets/Strife", ScenePath = Own + "/Game.unity";

        /// Copies the pieces of Mapbox's sample that the scene is based on.
        public static void Copy()
        {
            var package = UnityEditor.PackageManager.PackageInfo.FindForPackageName("com.mapbox.sdk").resolvedPath;
            FileUtil.DeleteFileOrDirectory(Sample);
            FileUtil.CopyFileOrDirectory(package + "/Samples~/LocationBasedGame", Sample);
            WriteToken();
            AssetDatabase.Refresh();
        }

        static void WriteToken()
        {
            const string key = "MAPBOX_PUBLIC_TOKEN=";
            var token = File.ReadLines("../.env").FirstOrDefault(l => l.StartsWith(key))?.Substring(key.Length).Trim();
            if (token == null || !token.StartsWith("pk.")) throw new Exception("MAPBOX_PUBLIC_TOKEN is missing from .env");
            Directory.CreateDirectory("Assets/Resources/Mapbox");
            // Telemetry would send players' locations to Mapbox.
            File.WriteAllText("Assets/Resources/Mapbox/MapboxConfiguration.txt",
                $"{{\"AccessToken\":\"{token}\",\"TelemetryEnabled\":false}}");
        }

        public static void Setup()
        {
            Settings();
            Scene();
            AssetDatabase.SaveAssets();
        }

        static void Settings()
        {
            PlayerSettings.companyName = "Strife";
            PlayerSettings.productName = "Strife";
            PlayerSettings.enableFrameTimingStats = true;
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.iOS, "com.playstrife.app");
            PlayerSettings.iOS.targetOSVersionString = "16.0";
            PlayerSettings.iOS.locationUsageDescription = "Strife shows you on the map and lets you act at places you are near.";
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
            var settings = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")[0]);
            settings.FindProperty("activeInputHandler").intValue = 0; // the Mapbox SDK uses the classic input system
            settings.ApplyModifiedPropertiesWithoutUndo();

            var path = Own + "/Pipeline.asset";
            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
            if (pipeline == null)
            {
                var renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(renderer, Own + "/Renderer.asset");
                pipeline = UniversalRenderPipelineAsset.Create(renderer);
                AssetDatabase.CreateAsset(pipeline, path);
            }
            pipeline.msaaSampleCount = 4;
            pipeline.shadowDistance = 700;
            pipeline.shadowCascadeCount = 2;
            pipeline.mainLightShadowmapResolution = 2048;
            pipeline.supportsHDR = true;
            var pipelineFields = new SerializedObject(pipeline);
            pipelineFields.FindProperty("m_SoftShadowsSupported").boolValue = true;
            pipelineFields.ApplyModifiedPropertiesWithoutUndo();
            Lens(AssetDatabase.LoadAssetAtPath<UniversalRendererData>(Own + "/Renderer.asset"));
            EditorUtility.SetDirty(pipeline);
            GraphicsSettings.defaultRenderPipeline = pipeline;

            // Unity otherwise picks up the Mapbox SDK's own copy of these settings,
            // which turns on an old rendering path that Unity 6.3 refuses to build.
            var globalPath = Own + "/UrpGlobalSettings.asset";
            if (AssetDatabase.LoadMainAssetAtPath(globalPath) == null)
                AssetDatabase.CopyAsset("Packages/com.mapbox.sdk/Runtime/Mapbox/Example/URP/UniversalRenderPipelineGlobalSettings.asset", globalPath);
            var global = AssetDatabase.LoadAssetAtPath<RenderPipelineGlobalSettings>(globalPath);
            var values = new SerializedObject(global);
            for (var p = values.GetIterator(); p.Next(true);)
                if (p.name == "m_EnableRenderCompatibilityMode") p.boolValue = false;
            values.ApplyModifiedPropertiesWithoutUndo();
            EditorGraphicsSettings.SetRenderPipelineGlobalSettingsAsset<UniversalRenderPipeline>(global);
        }

        /// Adds the close-up lens blur to the renderer.
        static void Lens(UniversalRendererData renderer)
        {
            if (renderer.rendererFeatures.Any(f => f is FullScreenPassRendererFeature)) return;
            var lens = ScriptableObject.CreateInstance<FullScreenPassRendererFeature>();
            lens.name = "Tilt shift";
            lens.passMaterial = Paint("TiltShift", "Strife/TiltShift");
            lens.injectionPoint = FullScreenPassRendererFeature.InjectionPoint.BeforeRenderingPostProcessing;
            AssetDatabase.AddObjectToAsset(lens, renderer);
            renderer.rendererFeatures.Add(lens);
            renderer.SetDirty();
            EditorUtility.SetDirty(renderer);
            AssetDatabase.SaveAssets();
        }

        static Material Paint(string name, string shader, string keyword = null)
        {
            var path = $"{Own}/World/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(Shader.Find(shader));
                AssetDatabase.CreateAsset(m, path);
            }
            m.shaderKeywords = keyword == null ? Array.Empty<string>() : new[] { keyword };
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            return m;
        }

        static VolumeProfile Grade()
        {
            const string path = Own + "/World/Grade.asset";
            AssetDatabase.DeleteAsset(path);
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, path);
            T Add<T>() where T : VolumeComponent
            {
                var c = profile.Add<T>(true);
                AssetDatabase.AddObjectToAsset(c, profile);
                return c;
            }
            Add<Tonemapping>().mode.value = TonemappingMode.Neutral;
            var bloom = Add<Bloom>();
            (bloom.threshold.value, bloom.intensity.value, bloom.scatter.value) = (1.05f, .55f, .6f);
            var color = Add<ColorAdjustments>();
            (color.postExposure.value, color.contrast.value, color.saturation.value) = (.05f, 7, 3);
            var vignette = Add<Vignette>();
            (vignette.intensity.value, vignette.smoothness.value) = (.2f, .5f);
            return profile;
        }

        static void Scene()
        {
            var scene = EditorSceneManager.OpenScene(Sample + "/LocationGame.unity");
            GameObject Find(string name) => scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true))
                .FirstOrDefault(t => t.name == name)?.gameObject ?? throw new Exception(name + " is missing from the sample scene");

            var map = Find("Map").GetComponent<MapboxMapBehaviour>();
            var player = Find("MapboxAstronaut").transform;
            var locations = Find("LocationModule").GetComponent<LocationProviderFactory>();
            var recenter = locations.GetComponent<ShiftMapForDistance>();
            var areaFile = AssetDatabase.LoadAssetAtPath<TextAsset>(Own + "/Resources/echo-park.json");
            var area = JsonUtility.FromJson<AreaMap.Area>(areaFile.text);
            var start = area.sites.First(s => s.name == "Echo Park Lake");
            // Beside the landmark, inside its reach but not in its pillar.
            var at = FormattableString.Invariant($"{start.lat - .0003},{start.lng}");

            // Map: drawn by us, starting at the lake.
            map.MapInformation = new Mapbox.BaseModule.Map.MapInformation(at, 45, 1, 15);
            UnityEngine.Object.DestroyImmediate(map.GetComponent<StaticApiLayerModuleScript>());
            UnityEngine.Object.DestroyImmediate(map.GetComponent<Mapbox.VectorModule.Unity.VectorLayerModuleScript>());
            var world = map.gameObject.AddComponent<MiniatureMap>();
            world.Settings.DataSettings = new() { CacheSize = 100, ClampDataLevelToMax = 15 };
            world.GroundMaterial = Paint("Ground", "Strife/Miniature", "_KIND_GROUND");
            world.BuildingMaterial = Paint("Building", "Strife/Miniature", "_KIND_BUILDING");
            world.WaterMaterial = Paint("Water", "Strife/Miniature", "_KIND_WATER");
            world.PlantMaterial = Paint("Plant", "Strife/Miniature", "_KIND_PLANT");
            var pieces = world.PieceMaterial = Paint("Piece", "Strife/Miniature", "_KIND_PIECE");
            world.GlowMaterial = Paint("Glow", "Strife/Glow");
            var life = map.gameObject.AddComponent<Life>();
            life.Look = world;
            life.Around = player;
            var hidden = new SerializedObject(map);
            hidden.FindProperty("_tileCreatorBehaviour").objectReferenceValue = null;
            hidden.FindProperty("_defaultTileMaterial").objectReferenceValue = Paint("Nothing", "Strife/Nothing");
            hidden.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(map);
            var factory = new SerializedObject(locations);
            factory.FindProperty("EditorLatitudeLongitude").stringValue = at;
            factory.ApplyModifiedPropertiesWithoutUndo();

            var sun = Find("Directional Light").GetComponent<Light>();
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 1;
            var sky = new GameObject("Sky").AddComponent<Sky>();
            sky.Sun = sun;
            (sky.Latitude, sky.Longitude) = (area.lat, area.lng);
            var grade = new GameObject("Grade").AddComponent<Volume>();
            grade.isGlobal = true;
            grade.sharedProfile = Grade();

            // Camera: ours instead of the sample's rig.
            var camera = Find("MapCamera").GetComponent<Camera>();
            camera.transform.SetParent(null);
            camera.tag = "MainCamera";
            camera.fieldOfView = 40;
            camera.nearClipPlane = 8;
            camera.farClipPlane = 14000;
            var cameraData = camera.GetUniversalAdditionalCameraData();
            cameraData.renderPostProcessing = true;
            cameraData.renderShadows = true;
            camera.clearFlags = CameraClearFlags.Skybox;
            RenderSettings.skybox = Paint("Sky", "Strife/Sky");
            camera.gameObject.AddComponent<OrbitCamera>().Target = player;
            recenter.TransformsToShift = recenter.TransformsToShift.Where(t => t != null && t.name != "CameraRoot").ToArray();
            foreach (var name in new[] { "CameraRoot", "Plane", "Minimap", "Infobox1", "Loading screen", "MaxRange", "Quad (1)", "Sphere" })
                UnityEngine.Object.DestroyImmediate(Find(name));
            Find("Attribution").SetActive(true); // required by Mapbox and OpenStreetMap

            var ours = new GameObject("Area").AddComponent<AreaMap>();
            ours.Map = map;
            ours.Recenter = recenter;
            ours.AreaFile = areaFile;
            ours.PieceMaterial = pieces;
            ours.Demo = true;

            var pawn = new GameObject("Player").AddComponent<Pawn>();
            pawn.Follow = player;
            pawn.Material = pieces;
            pawn.RingMaterial = Paint("Ring", "Strife/Glow", "_RING");
            foreach (var part in player.GetComponentsInChildren<Renderer>(true)) part.enabled = false;

            AddHud(map, locations, area.name);
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        }

        static void AddHud(MapboxMapBehaviour map, LocationProviderFactory locations, string areaName)
        {
            var canvas = new GameObject("HUD", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvas.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(390, 844);
            var safe = Child("Safe area", canvas.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            var bar = Child("Status", safe, new Vector2(0, 1), Vector2.one, new Vector2(16, -52), new Vector2(-16, -12));
            bar.gameObject.AddComponent<Image>().color = new Color(.08f, .09f, .11f, .85f);
            var status = Label(bar, 15);

            var button = Child("Switch", safe, Vector2.zero, new Vector2(1, 0), new Vector2(72, 40), new Vector2(-72, 90));
            button.gameObject.AddComponent<Image>().color = new Color(.95f, .70f, .22f);
            var label = Label(button, 17);
            label.color = new Color(.08f, .09f, .11f);

            var look = Child("Look", safe, Vector2.one, Vector2.one, new Vector2(-136, -96), new Vector2(-16, -60));
            look.gameObject.AddComponent<Image>().color = new Color(.08f, .09f, .11f, .85f);

            var hud = canvas.AddComponent<Hud>();
            hud.LookLabel = Label(look, 14);
            hud.SwitchLook = look.gameObject.AddComponent<Button>();
            hud.Map = map;
            hud.Location = locations;
            hud.AreaName = areaName;
            hud.Safe = safe;
            hud.Status = status;
            hud.ButtonLabel = label;
            hud.Switch = button.gameObject.AddComponent<Button>();
        }

        static RectTransform Child(string name, Transform parent, Vector2 min, Vector2 max, Vector2 offsetMin, Vector2 offsetMax)
        {
            var r = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            r.SetParent(parent, false);
            (r.anchorMin, r.anchorMax, r.offsetMin, r.offsetMax) = (min, max, offsetMin, offsetMax);
            return r;
        }

        static Text Label(RectTransform parent, int size)
        {
            var t = Child("Label", parent, Vector2.zero, Vector2.one, new Vector2(8, 0), new Vector2(-8, 0)).gameObject.AddComponent<Text>();
            t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            t.fontSize = size;
            t.alignment = TextAnchor.MiddleCenter;
            t.raycastTarget = false;
            return t;
        }

        public static void Build()
        {
            WriteToken();
            AssetDatabase.Refresh();
            foreach (var guid in AssetDatabase.FindAssets("t:Shader", new[] { Own }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                // Unity would otherwise ship it and draw it in pink.
                if (ShaderUtil.ShaderHasError(AssetDatabase.LoadAssetAtPath<Shader>(path))) throw new Exception("Broken shader: " + path);
            }
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath }, locationPathName = "Build/iOS", target = BuildTarget.iOS, options = BuildOptions.Development,
            });
            if (report.summary.result != BuildResult.Succeeded) throw new Exception("Build " + report.summary.result);
        }
    }

    /// Plays the scene without a window and saves pictures of it.
    [InitializeOnLoad]
    public static class Preview
    {
        const string Key = "strife-preview";
static readonly (float distance, float heading, float hour)[] Shots = { (210, 20, 15), (420, -30, 16.2f), (210, 95, 12), (210, 268, 20.5f), (170, 215, 14.5f), (3200, 0, 11) };
        static double next;
        static int shot;

        static Preview()
        {
            if (!SessionState.GetBool(Key, false)) return;
            EditorApplication.update += Tick;
            next = EditorApplication.timeSinceStartup + 25;
        }

        public static void Run()
        {
            EditorSceneManager.OpenScene("Assets/Strife/Game.unity");
            SessionState.SetBool(Key, true);
            EditorApplication.EnterPlaymode();
        }

        static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            var camera = Camera.main;
            var orbit = camera.GetComponent<OrbitCamera>();
            if (shot < Shots.Length) (orbit.Distance, orbit.Heading, UnityEngine.Object.FindFirstObjectByType<Sky>().Hour) = Shots[shot];
            if (EditorApplication.timeSinceStartup < next) return;
            var target = new RenderTexture(1170, 2532, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            camera.targetTexture = null;
            Directory.CreateDirectory("Build");
            File.WriteAllBytes($"Build/preview{shot}.png", image.EncodeToPNG());
            next = EditorApplication.timeSinceStartup + 8;
            if (++shot < Shots.Length) return;
            SessionState.SetBool(Key, false);
            EditorApplication.Exit(0);
        }
    }
}
